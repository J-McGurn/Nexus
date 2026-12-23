using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Preferences;
using Nexus.Domain.Calendars;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars;

/// <summary>
/// The current user's calendars and events. Every query names the owner as well as relying on the query filter. Tasks
/// and projects are only read here, for their dates.
/// </summary>
public sealed class CalendarService(
    NexusDbContext db, ICurrentUser currentUser, TimeProvider time, IUserPreferencesService preferences)
    : ICalendarService
{
    public async Task<IReadOnlyList<CalendarModel>> ListCalendarsAsync(CancellationToken cancellationToken) =>
        [.. (await SystemCalendarsAsync(cancellationToken))
            .OrderBy(row => row.Calendar.SortOrder)
            .ThenBy(row => row.Calendar.Id)
            .Select(row => ToModel(row.Calendar, row.Version))];

    public async Task<ServiceResult<CalendarModel>> UpdateCalendarAsync(
        Guid id, UpdateCalendarCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        CalendarRules.ValidateDisplay(errors, command);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<CalendarModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var calendar = await db.Calendars.SingleOrDefaultAsync(c => c.OwnerId == ownerId && c.Id == id, cancellationToken);
        if (calendar is null)
        {
            return new ServiceResult<CalendarModel>.NotFound();
        }

        var entry = db.Entry(calendar);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<CalendarModel>.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, version);
        calendar.Display(command.IsVisible!.Value, command.ColourKey!, command.SortOrder!.Value, time.GetStorableUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<CalendarModel>.Conflict();
        }

        return new ServiceResult<CalendarModel>.Ok(ToModel(calendar, ConcurrencyToken.Read(entry)));
    }

    public async Task<ServiceResult<CalendarItems>> ListItemsAsync(
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        CalendarRules.ValidateRange(errors, from, to);
        if (errors.HasErrors)
        {
            return new ServiceResult<CalendarItems>.Invalid(errors.ToDictionary());
        }

        var start = from!.Value.ToUniversalTime();
        var end = to!.Value.ToUniversalTime();
        var ownerId = currentUser.GetRequiredUserId();
        var calendars = (await SystemCalendarsAsync(cancellationToken))
            .ToDictionary(row => row.Calendar.Kind, row => row.Calendar.Id);

        // All-day events and dates have no zone. The days they are compared with are the days of the range in the
        // user's own zone, which is the zone the frontend shows the calendar in.
        var zone = await UserZoneAsync(cancellationToken);
        var fromDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
        var localEnd = TimeZoneInfo.ConvertTime(end, zone).DateTime;
        var toDay = DateOnly.FromDateTime(localEnd);
        if (localEnd.TimeOfDay > TimeSpan.Zero)
        {
            toDay = toDay.AddDays(1);
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);

        // One more than the limit from each source is enough to know that there is more.
        const int Fetch = CalendarRules.ItemsMax + 1;
        var events = db.CalendarEvents.AsNoTracking().Where(e => e.OwnerId == ownerId);

        var allDay = await events
            .Where(e => e.IsAllDay && e.StartDate < toDay && e.EndDate > fromDay)
            .OrderBy(e => e.StartDate).ThenBy(e => e.Id)
            .Take(Fetch)
            .Select(e => new { Event = e, Version = EF.Property<uint>(e, ConcurrencyToken.ColumnName) })
            .ToListAsync(cancellationToken);

        var timed = await events
            .Where(e => !e.IsAllDay && e.StartUtc < end && e.EndUtc > start)
            .OrderBy(e => e.StartUtc).ThenBy(e => e.Id)
            .Take(Fetch)
            .Select(e => new { Event = e, Version = EF.Property<uint>(e, ConcurrencyToken.ColumnName) })
            .ToListAsync(cancellationToken);

        var tasks = await db.Tasks.AsNoTracking()
            .Where(t => t.OwnerId == ownerId && t.DueDate >= fromDay && t.DueDate < toDay && t.Status != TaskItemStatus.Cancelled)
            .OrderBy(t => t.DueDate).ThenBy(t => t.Id)
            .Take(Fetch)
            .Select(t => new
            {
                t.Id,
                t.Title,
                t.KeyPrefix,
                t.KeyNumber,
                t.Status,
                t.DueDate,
                Version = EF.Property<uint>(t, ConcurrencyToken.ColumnName),
            })
            .ToListAsync(cancellationToken);

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.OwnerId == ownerId && p.TargetDate >= fromDay && p.TargetDate < toDay)
            .OrderBy(p => p.TargetDate).ThenBy(p => p.Id)
            .Take(Fetch)
            .Select(p => new { p.Id, p.Name, p.Status, p.TargetDate, Version = EF.Property<uint>(p, ConcurrencyToken.ColumnName) })
            .ToListAsync(cancellationToken);

        var items = allDay.Concat(timed)
            .Select(row => new CalendarItem(
                CalendarItemKind.Event, row.Event.Id, row.Event.CalendarId, row.Event.Title, row.Event.IsAllDay,
                row.Event.StartDate, row.Event.EndDate, row.Event.StartUtc, row.Event.EndUtc, row.Event.TimeZoneId,
                ConcurrencyToken.Format(row.Version)))
            .Concat(tasks.Select(t => new CalendarItem(
                CalendarItemKind.Task, t.Id, calendars[CalendarKind.Tasks], t.Title, true,
                t.DueDate, t.DueDate!.Value.AddDays(1), null, null, null, ConcurrencyToken.Format(t.Version))
            {
                Key = $"{t.KeyPrefix}-{t.KeyNumber}",
                TaskStatus = t.Status,
                Completed = t.Status == TaskItemStatus.Done,
                Overdue = t.Status != TaskItemStatus.Done && t.DueDate < today,
            }))
            .Concat(projects.Select(p => new CalendarItem(
                CalendarItemKind.Project, p.Id, calendars[CalendarKind.Projects], p.Name, true,
                p.TargetDate, p.TargetDate!.Value.AddDays(1), null, null, null, ConcurrencyToken.Format(p.Version))
            {
                Archived = p.Status == ProjectStatus.Archived,
            }))
            // By the day each starts on in the user's zone, all-day entries first, then by time.
            .OrderBy(item => item.StartDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.StartUtc!.Value, zone).DateTime))
            .ThenByDescending(item => item.AllDay)
            .ThenBy(item => item.StartUtc)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .ToList();

        var truncated = items.Count > CalendarRules.ItemsMax;
        return new ServiceResult<CalendarItems>.Ok(new CalendarItems(
            truncated ? items.GetRange(0, CalendarRules.ItemsMax) : items, truncated));
    }

    public async Task<ServiceResult<EventModel>> GetEventAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.Id == id)
            .Select(e => new { Event = e, Version = EF.Property<uint>(e, ConcurrencyToken.ColumnName) })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? new ServiceResult<EventModel>.NotFound()
            : new ServiceResult<EventModel>.Ok(ToModel(row.Event, row.Version));
    }

    public async Task<ServiceResult<EventModel>> CreateEventAsync(
        CreateEventCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description, location) = CalendarRules.ValidateText(
            errors, command.Title, command.Description, command.Location);
        var schedule = CalendarRules.ValidateSchedule(errors, command.AllDay ?? false, command.Schedule, out var adjustments);

        var ownerId = currentUser.GetRequiredUserId();
        var kind = command.CalendarId is { } calendarId
            ? await db.Calendars.AsNoTracking()
                .Where(c => c.OwnerId == ownerId && c.Id == calendarId)
                .Select(c => (CalendarKind?)c.Kind)
                .SingleOrDefaultAsync(cancellationToken)
            : null;

        // Another user's calendar and one that does not exist are refused with the same message.
        if (kind is null)
        {
            errors.Add("calendarId", CalendarRules.InvalidCalendarMessage);
        }
        else if (kind != CalendarKind.Personal)
        {
            errors.Add("calendarId", CalendarRules.CalendarHoldsNoEventsMessage);
        }

        if (errors.HasErrors)
        {
            return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
        }

        var created = CalendarEvent.Create(
            ownerId, command.CalendarId!.Value, title, description, location, schedule!, time.GetStorableUtcNow());
        db.CalendarEvents.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        return new ServiceResult<EventModel>.Ok(ToModel(created, ConcurrencyToken.Read(db.Entry(created)), adjustments));
    }

    public async Task<ServiceResult<EventModel>> UpdateEventAsync(
        Guid id, UpdateEventCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description, location) = CalendarRules.ValidateText(
            errors, command.Title, command.Description, command.Location);
        var schedule = CalendarRules.ValidateSchedule(errors, command.AllDay ?? false, command.Schedule, out var adjustments);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
        }

        return await ChangeAsync(
            id,
            version,
            calendarEvent => calendarEvent.Update(title, description, location, schedule!, time.GetStorableUtcNow()),
            adjustments,
            cancellationToken);
    }

    public async Task<ServiceResult<EventModel>> RescheduleEventAsync(
        Guid id, RescheduleEventCommand command, CancellationToken cancellationToken)
    {
        // Whether the event is all-day decides what the request must give, so the event is read first.
        var ownerId = currentUser.GetRequiredUserId();
        var allDay = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.Id == id)
            .Select(e => (bool?)e.IsAllDay)
            .SingleOrDefaultAsync(cancellationToken);
        if (allDay is null)
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        var errors = new ValidationErrors();
        var schedule = CalendarRules.ValidateSchedule(errors, allDay.Value, command.Schedule, out var adjustments);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
        }

        return await ChangeAsync(
            id,
            version,
            calendarEvent => calendarEvent.Reschedule(schedule!, time.GetStorableUtcNow()),
            adjustments,
            cancellationToken);
    }

    public async Task<ServiceResult> DeleteEventAsync(Guid id, uint version, CancellationToken cancellationToken)
    {
        var calendarEvent = await LoadAsync(id, cancellationToken);
        if (calendarEvent is null)
        {
            return new ServiceResult.NotFound();
        }

        var entry = db.Entry(calendarEvent);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, version);
        db.CalendarEvents.Remove(calendarEvent);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult.Conflict();
        }

        return new ServiceResult.Ok();
    }

    private async Task<ServiceResult<EventModel>> ChangeAsync(
        Guid id,
        uint version,
        Action<CalendarEvent> change,
        IReadOnlySet<LocalTimeAdjustment> adjustments,
        CancellationToken cancellationToken)
    {
        var calendarEvent = await LoadAsync(id, cancellationToken);
        if (calendarEvent is null)
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        // Compared here so that a stale request is refused even when it would change nothing, and set as the expected
        // value so that a change made between this check and the save is refused by the database.
        var entry = db.Entry(calendarEvent);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<EventModel>.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, version);
        change(calendarEvent);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<EventModel>.Conflict();
        }

        return new ServiceResult<EventModel>.Ok(ToModel(calendarEvent, ConcurrencyToken.Read(entry), adjustments));
    }

    private Task<CalendarEvent?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.CalendarEvents.SingleOrDefaultAsync(e => e.OwnerId == ownerId && e.Id == id, cancellationToken);
    }

    private async Task<TimeZoneInfo> UserZoneAsync(CancellationToken cancellationToken)
    {
        var saved = (await preferences.GetAsync(cancellationToken)).TimeZoneId;

        // UTC until the user has a zone, or when the runtime no longer knows the saved one.
        return TimeZones.TryFind(saved, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    private async Task<List<CalendarRow>> SystemCalendarsAsync(CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var rows = await ReadCalendarsAsync(ownerId, cancellationToken);
        var missing = Enum.GetValues<CalendarKind>().Except(rows.Select(row => row.Calendar.Kind)).ToList();
        if (missing.Count == 0)
        {
            return rows;
        }

        // One row in each save. Two first reads that run together then wait for each other on one unique key at a
        // time, and cannot deadlock as two inserts of all three could.
        var now = time.GetStorableUtcNow();
        foreach (var kind in missing)
        {
            db.Calendars.Add(NexusCalendar.CreateSystem(ownerId, kind, now));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
            {
                // Another read created this one meanwhile.
            }

            db.ChangeTracker.Clear();
        }

        return await ReadCalendarsAsync(ownerId, cancellationToken);
    }

    private Task<List<CalendarRow>> ReadCalendarsAsync(Guid ownerId, CancellationToken cancellationToken) =>
        db.Calendars.AsNoTracking()
            .Where(c => c.OwnerId == ownerId)
            .Select(c => new CalendarRow(c, EF.Property<uint>(c, ConcurrencyToken.ColumnName)))
            .ToListAsync(cancellationToken);

    private static CalendarModel ToModel(NexusCalendar calendar, uint version) =>
        new(calendar.Id, calendar.Kind, calendar.Name, calendar.ColourKey, calendar.IsVisible, calendar.SortOrder,
            ConcurrencyToken.Format(version));

    private static EventModel ToModel(
        CalendarEvent calendarEvent, uint version, IReadOnlySet<LocalTimeAdjustment>? adjustments = null) =>
        new(
            calendarEvent.Id,
            calendarEvent.CalendarId,
            calendarEvent.Title,
            calendarEvent.Description,
            calendarEvent.Location,
            calendarEvent.Schedule,
            calendarEvent.Origin,
            calendarEvent.CreatedUtc,
            calendarEvent.UpdatedUtc,
            ConcurrencyToken.Format(version),
            adjustments ?? new HashSet<LocalTimeAdjustment>());

    private sealed record CalendarRow(NexusCalendar Calendar, uint Version);
}
