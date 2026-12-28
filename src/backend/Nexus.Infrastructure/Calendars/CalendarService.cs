using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Preferences;
using Nexus.Domain.Calendars;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Calendars.Google;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars;

/// <summary>
/// The current user's calendars and events. Every query names the owner as well as relying on the query filter. Tasks
/// and projects are only read here, for their dates.
/// </summary>
public sealed class CalendarService(
    NexusDbContext db,
    ICurrentUser currentUser,
    TimeProvider time,
    IUserPreferencesService preferences,
    IRecurrenceExpander expander)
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
        var all = await SystemCalendarsAsync(cancellationToken);
        var calendars = all
            .Where(row => row.Calendar.Kind != CalendarKind.Google)
            .ToDictionary(row => row.Calendar.Kind, row => row.Calendar.Id);
        var unchosen = all.Where(row => !row.Calendar.IsSelected).Select(row => row.Calendar.Id).ToList();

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
        // Which Google calendars can be written to, and which events are still on their way to Google.
        var connected = await db.CalendarAccounts.AsNoTracking()
            .Where(a => a.OwnerId == ownerId && a.Status == CalendarAccountStatus.Connected)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var writable = all
            .Where(row => row.Calendar is { IsSelected: true, CanModify: true, AccountId: { } account } && connected.Contains(account))
            .Select(row => row.Calendar.Id)
            .ToHashSet();
        var sending = connected.Count == 0 && all.All(row => row.Calendar.AccountId is null)
            ? SendStates.None
            : await SendStates.ReadAsync(db, ownerId, cancellationToken);
        var events = await EventItemsAsync(
            ownerId, unchosen, new Marks(writable, sending), start, end, fromDay, toDay, Fetch, cancellationToken);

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

        var items = events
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

    public async Task<ServiceResult<EventModel>> GetEventAsync(
        Guid id, DateTime? occurrenceStart, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.Id == id && e.RecurringEventId == null)
            .Select(e => new { Event = e, Version = EF.Property<uint>(e, ConcurrencyToken.ColumnName) })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        var series = row.Event;
        if (series.Origin == EventOrigin.Google)
        {
            var sending = await SendStates.ReadAsync(db, ownerId, cancellationToken);
            var mirrored = series.RecurrenceRule is null
                ? new ServiceResult<EventModel>.Ok(ToModel(series, row.Version))
                : await MirroredOccurrenceAsync(series, row.Version, occurrenceStart, cancellationToken);
            if (mirrored is not ServiceResult<EventModel>.Ok { Value: var found })
            {
                return mirrored;
            }

            // An occurrence's own row, where it has one, can be on its way apart from its series.
            var own = found.IsException
                ? await db.CalendarEvents.AsNoTracking()
                    .Where(e => e.OwnerId == ownerId && e.RecurringEventId == id && e.OriginalStartLocal == occurrenceStart)
                    .Select(e => e.Id)
                    .ToListAsync(cancellationToken)
                : [];
            var (state, error) = sending.Of([series.Id, .. own]);
            return new ServiceResult<EventModel>.Ok(found with { Send = state, SendError = error });
        }

        if (series.RecurrenceRule is null)
        {
            return new ServiceResult<EventModel>.Ok(ToModel(series, row.Version));
        }

        var rule = RuleOf(series);
        var exceptions = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.RecurringEventId == id)
            .ToListAsync(cancellationToken);
        if (occurrenceStart is not { } key)
        {
            return new ServiceResult<EventModel>.Ok(
                ToModel(series, row.Version) with { Rule = rule });
        }

        var changed = exceptions.SingleOrDefault(e => e.OriginalStartLocal == key);
        if (changed?.Status == EventStatus.Cancelled || (changed is null && !Produces(series.Schedule, rule, key)))
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        var shown = changed ?? series;
        var schedule = changed?.Schedule ?? series.Schedule.On(DateOnly.FromDateTime(key));
        return new ServiceResult<EventModel>.Ok(ToModel(shown, row.Version) with
        {
            Id = series.Id,
            Schedule = schedule,
            Rule = rule,
            OccurrenceStart = key,
            IsException = changed is not null,
        });
    }

    // One occurrence of a mirrored series, or the series itself. Its rule is described when NEXUS can read it.
    private async Task<ServiceResult<EventModel>> MirroredOccurrenceAsync(
        CalendarEvent series, uint version, DateTime? occurrenceStart, CancellationToken cancellationToken)
    {
        var rule = ReadRule(series);
        var model = ToModel(series, version) with { Rule = rule, IsRecurring = true };
        if (occurrenceStart is not { } key)
        {
            return new ServiceResult<EventModel>.Ok(model);
        }

        var ownerId = currentUser.GetRequiredUserId();
        var day = DateOnly.FromDateTime(key);
        var changed = (await db.CalendarEvents.AsNoTracking()
                .Where(e => e.OwnerId == ownerId && e.RecurringEventId == series.Id)
                .ToListAsync(cancellationToken))
            .FirstOrDefault(e => DateOnly.FromDateTime(e.OriginalStartLocal!.Value) == day);
        var days = ProviderSeries.Days(expander, series, day, day);
        if (changed?.Status == EventStatus.Cancelled
            || (changed is null && (days is null ? day != series.Schedule.FirstDay : !days.Contains(day))))
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        var shown = changed ?? series;
        return new ServiceResult<EventModel>.Ok(ToModel(shown, version) with
        {
            Id = series.Id,
            Schedule = changed?.Schedule ?? (days is null ? series.Schedule : series.Schedule.On(day)),
            Rule = rule,
            IsRecurring = true,
            OccurrenceStart = key,
            IsException = changed is not null,
        });
    }

    public async Task<ServiceResult<EventModel>> CreateEventAsync(
        CreateEventCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description, location) = CalendarRules.ValidateText(
            errors, command.Title, command.Description, command.Location);
        var schedule = CalendarRules.ValidateSchedule(
            errors, command.AllDay ?? false, command.Schedule, out var adjustments, command.Recurrence is not null);
        var rule = command.Recurrence is { } input ? CalendarRules.ValidateRecurrence(errors, input) : null;
        if (rule is not null && schedule is not null)
        {
            if (!rule.CanStartOn(schedule.FirstDay))
            {
                errors.Add(
                    rule.Frequency == RecurrenceFrequency.Weekly ? "recurrence.weekdays" : "recurrence.monthlyMode",
                    "The start date is not a day that this repeat includes.");
            }
            else
            {
                rule = Ending(errors, rule, command.Recurrence!, schedule.FirstDay);
            }
        }

        var ownerId = currentUser.GetRequiredUserId();
        var kind = command.CalendarId is { } calendarId
            ? await db.Calendars.AsNoTracking()
                .Where(c => c.OwnerId == ownerId && c.Id == calendarId)
                .Select(c => (CalendarKind?)c.Kind)
                .SingleOrDefaultAsync(cancellationToken)
            : null;

        NexusCalendar? google = null;
        if (kind == CalendarKind.Google)
        {
            var (calendar, refusal) = await WritableAsync(command.CalendarId!.Value, cancellationToken);
            if (refusal is not null)
            {
                return refusal.As<EventModel>();
            }

            google = calendar;
        }

        // Another user's calendar and one that does not exist are refused with the same message.
        if (kind is null)
        {
            errors.Add("calendarId", CalendarRules.InvalidCalendarMessage);
        }
        else if (kind is not (CalendarKind.Personal or CalendarKind.Google))
        {
            errors.Add("calendarId", CalendarRules.CalendarHoldsNoEventsMessage);
        }

        if (errors.HasErrors)
        {
            return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
        }

        var now = time.GetStorableUtcNow();
        var created = CalendarEvent.Create(
            ownerId, command.CalendarId!.Value, title, description, location, schedule!, now);
        created.Repeat(rule, now);
        db.CalendarEvents.Add(created);
        if (google is not null)
        {
            await GoogleOutbox.RecordAsync(db, google, now, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await DueNowAsync(google, now, cancellationToken);
        return new ServiceResult<EventModel>.Ok(
            ToModel(created, ConcurrencyToken.Read(db.Entry(created)), adjustments) with
            {
                Rule = rule,
                OccurrenceStart = rule is null ? null : schedule!.OccurrenceKey(schedule.FirstDay),
                Send = google is null ? SendState.Sent : SendState.Pending,
            });
    }

    public async Task<ServiceResult<EventModel>> UpdateEventAsync(
        Guid id, UpdateEventCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description, location) = CalendarRules.ValidateText(
            errors, command.Title, command.Description, command.Location);
        var target = command.Target ?? new EditTarget();
        var schedule = CalendarRules.ValidateSchedule(
            errors, command.AllDay ?? false, command.Schedule, out var adjustments, command.Recurrence is not null);
        var rule = command.Recurrence is { } input ? CalendarRules.ValidateRecurrence(errors, input) : null;
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
        }

        return await ChangeAsync(
            id,
            version,
            target,
            adjustments,
            series => new Requested(title, description, location, schedule!, rule, command.Recurrence),
            cancellationToken);
    }

    public async Task<ServiceResult<EventModel>> RescheduleEventAsync(
        Guid id, RescheduleEventCommand command, CancellationToken cancellationToken)
    {
        // Whether what moves is all-day decides what the request must give, so it is read first.
        var ownerId = currentUser.GetRequiredUserId();
        var target = command.Target ?? new EditTarget();
        var allDay = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId
                && ((e.Id == id && e.RecurringEventId == null)
                    || (e.RecurringEventId == id && e.OriginalStartLocal == target.OccurrenceStart)))
            // The occurrence's own row, when it has one, is the one that moves.
            .OrderByDescending(e => e.RecurringEventId != null)
            .Select(e => (bool?)e.IsAllDay)
            .FirstOrDefaultAsync(cancellationToken);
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
            id, version, target, adjustments, current => Moved(current, schedule!), cancellationToken);
    }

    public async Task<ServiceResult> DeleteEventAsync(
        Guid id, uint version, EditTarget target, CancellationToken cancellationToken)
    {
        var series = await LoadAsync(id, cancellationToken);
        if (series is null)
        {
            return new ServiceResult.NotFound();
        }

        NexusCalendar? google = null;
        if (series.Origin == EventOrigin.Google)
        {
            var (calendar, refusal) = await WritableAsync(series.CalendarId, cancellationToken);
            refusal ??= target.Scope is EditScope.Occurrence or EditScope.Following ? Uneditable(series) : null;
            if (refusal is not null)
            {
                return refusal.Plain();
            }

            google = calendar;
        }

        var entry = db.Entry(series);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, version);
        if (series.RecurrenceRule is not null
            && (target.Scope is null || (target.Scope != EditScope.Series && target.OccurrenceStart is null)))
        {
            throw new ArgumentException("A change to a series needs a scope and an occurrence.", nameof(target));
        }

        if (series.RecurrenceRule is null || target.Scope == EditScope.Series)
        {
            // The database removes a series' rows with it.
            db.CalendarEvents.Remove(series);
        }
        else
        {
            var exceptions = await ExceptionsAsync(series.Id, cancellationToken);
            var rule = RuleOf(series);
            var key = target.OccurrenceStart.GetValueOrDefault();
            var changed = exceptions.SingleOrDefault(e => e.OriginalStartLocal == key);
            if (changed?.Status == EventStatus.Cancelled || (changed is null && !Produces(series.Schedule, rule, key)))
            {
                return new ServiceResult.NotFound();
            }

            var day = DateOnly.FromDateTime(key);
            var now = time.GetStorableUtcNow();
            if (target.Scope == EditScope.Occurrence)
            {
                if (changed is null)
                {
                    changed = CalendarEvent.ForOccurrence(series, key, series.Schedule.On(day), now);
                    db.CalendarEvents.Add(changed);
                }

                changed.Cancel(now);
                series.Touch(now);
            }
            else if (day == series.Schedule.FirstDay)
            {
                db.CalendarEvents.Remove(series);
            }
            else
            {
                series.Repeat(rule.EndingOn(day.AddDays(-1)), now);
                series.Touch(now);
                db.CalendarEvents.RemoveRange(exceptions.Where(e => e.OriginalStartLocal >= key));
            }
        }

        var deletedAt = time.GetStorableUtcNow();
        if (google is not null)
        {
            await GoogleOutbox.RecordAsync(db, google, deletedAt, cancellationToken);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult.Conflict();
        }

        await DueNowAsync(google, deletedAt, cancellationToken);
        return new ServiceResult.Ok();
    }

    /// <summary>What a change asks for, as the occurrence that was opened should now be.</summary>
    private sealed record Requested(
        string Title,
        string? Description,
        string? Location,
        EventSchedule Schedule,
        RecurrenceRule? Rule,
        RecurrenceInput? Input);

    /// <summary>The event or occurrence a change starts from.</summary>
    private sealed record Current(CalendarEvent Shown, EventSchedule Schedule, RecurrenceRule? Rule);

    // A move changes the times only. The days of a series' rule move with it, and so does the date it ends on, so that
    // it keeps its number of occurrences.
    private static Requested Moved(Current current, EventSchedule schedule)
    {
        var rule = current.Rule?.MovedBy(current.Schedule.FirstDay, schedule.FirstDay);
        if (rule?.Until is { } until)
        {
            var moved = until.AddDays(schedule.FirstDay.DayNumber - current.Schedule.FirstDay.DayNumber);
            rule = rule.EndingOn(moved > EventSchedule.DateMaximum ? EventSchedule.DateMaximum : moved);
        }

        return new Requested(current.Shown.Title, current.Shown.Description, current.Shown.Location, schedule, rule, null);
    }

    private async Task<ServiceResult<EventModel>> ChangeAsync(
        Guid id,
        uint version,
        EditTarget target,
        IReadOnlySet<LocalTimeAdjustment> adjustments,
        Func<Current, Requested> request,
        CancellationToken cancellationToken)
    {
        var series = await LoadAsync(id, cancellationToken);
        if (series is null)
        {
            return new ServiceResult<EventModel>.NotFound();
        }

        NexusCalendar? google = null;
        if (series.Origin == EventOrigin.Google)
        {
            var (calendar, refusal) = await WritableAsync(series.CalendarId, cancellationToken);
            refusal ??= Uneditable(series);
            if (refusal is not null)
            {
                return refusal.As<EventModel>();
            }

            google = calendar;
        }

        // Compared here so that a stale request is refused even when it would change nothing, and set as the expected
        // value so that a change made between this check and the save is refused by the database. Every change to a
        // series also changes the series' own row, so one version covers all its occurrences.
        var entry = db.Entry(series);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<EventModel>.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, version);
        var now = time.GetStorableUtcNow();
        var errors = new ValidationErrors();
        EventModel answer;

        if (series.RecurrenceRule is null)
        {
            var requested = request(new Current(series, series.Schedule, null));
            var rule = requested.Rule;
            if (rule is not null)
            {
                rule = Starting(errors, rule, requested.Input, requested.Schedule, series.Schedule.FirstDay, out var moved);
                requested = requested with { Schedule = moved };
            }

            if (errors.HasErrors)
            {
                return new ServiceResult<EventModel>.Invalid(errors.ToDictionary());
            }

            series.Update(requested.Title, requested.Description, requested.Location, requested.Schedule, now);
            series.Repeat(rule, now);
            answer = ToModel(series, 0, adjustments) with
            {
                Rule = rule,
                OccurrenceStart = rule is null ? null : series.Schedule.OccurrenceKey(series.Schedule.FirstDay),
            };
        }
        else
        {
            var result = await ChangeSeriesAsync(series, target, adjustments, request, errors, now, cancellationToken);
            if (result is null)
            {
                return errors.HasErrors
                    ? new ServiceResult<EventModel>.Invalid(errors.ToDictionary())
                    : new ServiceResult<EventModel>.NotFound();
            }

            answer = result;
        }

        if (target.Preview)
        {
            // What was changed in memory is dropped with the request.
            return new ServiceResult<EventModel>.Ok(answer with { Version = ConcurrencyToken.Format(version) });
        }

        if (google is not null)
        {
            await GoogleOutbox.RecordAsync(db, google, now, cancellationToken);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<EventModel>.Conflict();
        }

        await DueNowAsync(google, now, cancellationToken);
        answer = answer with { Origin = series.Origin, Send = google is null ? SendState.Sent : SendState.Pending };

        // The version of whichever row now holds the series.
        var holder = db.ChangeTracker.Entries<CalendarEvent>().Single(e => e.Entity.Id == answer.Id);
        return new ServiceResult<EventModel>.Ok(
            answer with { Version = ConcurrencyToken.Format(ConcurrencyToken.Read(holder)) });
    }

    // Null when the occurrence does not exist, or with the reasons added to errors.
    private async Task<EventModel?> ChangeSeriesAsync(
        CalendarEvent series,
        EditTarget target,
        IReadOnlySet<LocalTimeAdjustment> adjustments,
        Func<Current, Requested> request,
        ValidationErrors errors,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (target.Scope is not { } scope)
        {
            errors.Add("scope", CalendarRules.ScopeRequiredMessage);
            return null;
        }

        if (scope != EditScope.Series && target.OccurrenceStart is null)
        {
            errors.Add("occurrenceStart", CalendarRules.OccurrenceRequiredMessage);
            return null;
        }

        var before = series.Schedule;
        var rule = RuleOf(series);
        var exceptions = await ExceptionsAsync(series.Id, cancellationToken);
        var key = target.OccurrenceStart ?? before.OccurrenceKey(before.FirstDay);
        var day = DateOnly.FromDateTime(key);
        var changed = exceptions.SingleOrDefault(e => e.OriginalStartLocal == key);
        if (changed?.Status == EventStatus.Cancelled || (changed is null && !Produces(before, rule, key)))
        {
            return null;
        }

        var current = new Current(changed ?? series, changed?.Schedule ?? before.On(day), rule);
        var requested = request(current);

        if (scope == EditScope.Occurrence)
        {
            // A rule that is sent back unchanged is no change.
            if (requested.Input is not null && requested.Rule!.Pattern(day) is var pattern
                && (pattern != rule.Pattern(day) || requested.Rule.Until != rule.Until))
            {
                errors.Add("recurrence", CalendarRules.OneOccurrenceCannotRepeatMessage);
                return null;
            }

            if (changed is null)
            {
                changed = CalendarEvent.ForOccurrence(series, key, current.Schedule, now);
                db.CalendarEvents.Add(changed);
            }

            changed.Update(requested.Title, requested.Description, requested.Location, requested.Schedule, now);
            series.Touch(now);
            return ToModel(changed, 0, adjustments) with
            {
                Id = series.Id,
                Rule = rule,
                OccurrenceStart = key,
                IsException = true,
            };
        }

        // The first occurrence and all that follow are the whole series.
        var whole = scope == EditScope.Series || day == before.FirstDay;
        if (!whole && !expander.Days(rule, before.FirstDay, EventSchedule.DateMaximum).Any(later => later > day))
        {
            errors.Add("scope", CalendarRules.NoLaterOccurrencesMessage);
            return null;
        }

        // What was changed about the occurrence is changed about the series: what was left alone stays the series' own.
        var title = requested.Title == current.Shown.Title ? series.Title : requested.Title;
        var description = requested.Description == current.Shown.Description ? series.Description : requested.Description;
        var location = requested.Location == current.Shown.Location ? series.Location : requested.Location;
        var schedule = Shifted(before, whole ? before.FirstDay : day, current.Schedule, requested.Schedule);
        if (schedule is null)
        {
            errors.Add("endLocal", CalendarRules.EndNotAfterStartMessage);
            return null;
        }

        var newRule = requested.Rule;
        if (newRule is not null)
        {
            newRule = Starting(
                errors, newRule, requested.Input, schedule, whole ? before.FirstDay : day, out schedule);
        }

        if (errors.HasErrors)
        {
            return null;
        }

        var (oldTitle, oldDescription, oldLocation) = (series.Title, series.Description, series.Location);
        CalendarEvent holder;
        List<CalendarEvent> rows;
        if (whole)
        {
            series.Update(title, description, location, schedule, now);
            // A provider's rule is rewritten only when it really changes, so that what NEXUS does not write is kept.
            if (series.Origin != EventOrigin.Google || schedule.FirstDay != before.FirstDay || !Same(rule, newRule))
            {
                series.Repeat(newRule, now);
            }

            series.Touch(now);
            (holder, rows) = (series, exceptions);
        }
        else
        {
            series.Repeat(rule.EndingOn(day.AddDays(-1)), now);
            series.Touch(now);
            holder = CalendarEvent.Create(
                series.OwnerId, series.CalendarId, title, description, location, schedule, now);
            holder.Repeat(newRule, now);
            db.CalendarEvents.Add(holder);
            rows = [.. exceptions.Where(e => e.OriginalStartLocal >= key)];
        }

        var reset = new List<ResetOccurrence>();
        foreach (var row in rows.OrderBy(row => row.OriginalStartLocal))
        {
            var rowKey = row.OriginalStartLocal!.Value;
            var rowDay = DateOnly.FromDateTime(rowKey);
            // A row stays while the new series still has an occurrence at its date and time. The split occurrence
            // itself is now the first of the new series, as it was asked to be.
            var keeps = newRule is not null
                && (whole || rowKey != key)
                && row.OriginalStartTimeZoneId == schedule.TimeZoneId
                && Produces(schedule, newRule, rowKey);
            if (!keeps)
            {
                // The occurrence a split starts at is carried over in the request itself. A deleted occurrence is only
                // a loss if the series would have one on that day again.
                var carried = !whole && rowKey == key;
                var returns = newRule is null
                    ? rowDay == schedule.FirstDay
                    : expander.Days(newRule, schedule.FirstDay, rowDay, rowDay).Any();
                if (!carried && (row.Status == EventStatus.Confirmed || returns))
                {
                    reset.Add(new ResetOccurrence(rowKey, row.Title, row.Status == EventStatus.Cancelled));
                }

                db.CalendarEvents.Remove(row);
                continue;
            }

            if (!whole)
            {
                row.MoveToSeries(holder, now);
            }

            if (row.Status == EventStatus.Confirmed)
            {
                // What the row had not changed follows the series.
                row.Update(
                    row.Title == oldTitle ? holder.Title : row.Title,
                    row.Description == oldDescription ? holder.Description : row.Description,
                    row.Location == oldLocation ? holder.Location : row.Location,
                    row.Schedule == before.On(rowDay) ? schedule.On(rowDay) : row.Schedule,
                    now);
            }
        }

        // The occurrence that was opened, where it is now, so that the client can find it again.
        var opened = schedule.OccurrenceKey(requested.Schedule.FirstDay);
        return ToModel(holder, 0, adjustments) with
        {
            Reset = reset,
            Rule = newRule,
            OccurrenceStart = newRule is null
                ? null
                : Produces(schedule, newRule, opened) ? opened : schedule.OccurrenceKey(schedule.FirstDay),
        };
    }

    /// <summary>
    /// The series' own times after a change to one occurrence is applied to it: the start moves by as much as the
    /// occurrence's did, on the wall clock, and the length changes by as much. Null when nothing would be left of it.
    /// </summary>
    private static EventSchedule? Shifted(
        EventSchedule series, DateOnly from, EventSchedule shown, EventSchedule requested)
    {
        var days = requested.FirstDay.DayNumber - shown.FirstDay.DayNumber;
        var first = from.AddDays(days);
        if (!EventSchedule.IsInRange(first))
        {
            return null;
        }

        if (requested.IsAllDay)
        {
            var asked = requested.EndDate!.Value.DayNumber - requested.StartDate!.Value.DayNumber;
            var length = series.IsAllDay && shown.IsAllDay
                ? series.EndDate!.Value.DayNumber - series.StartDate!.Value.DayNumber
                    + asked - (shown.EndDate!.Value.DayNumber - shown.StartDate!.Value.DayNumber)
                : asked;
            return length >= 1 && EventSchedule.IsInRange(first.AddDays(length - 1))
                ? EventSchedule.AllDay(first, first.AddDays(length))
                : null;
        }

        var askedLength = requested.EndLocal!.Value - requested.StartLocal!.Value;
        DateTime start;
        TimeSpan span;
        if (series.IsAllDay || shown.IsAllDay)
        {
            start = first.ToDateTime(TimeOnly.FromDateTime(requested.StartLocal.Value));
            span = askedLength;
        }
        else
        {
            start = series.OccurrenceKey(from) + (requested.StartLocal.Value - shown.StartLocal!.Value);
            span = series.EndLocal!.Value - series.StartLocal!.Value
                + (askedLength - (shown.EndLocal!.Value - shown.StartLocal.Value));
        }

        var finish = start + span;
        return EventSchedule.IsInRange(DateOnly.FromDateTime(start)) && EventSchedule.IsInRange(DateOnly.FromDateTime(finish))
            ? EventSchedule.Timed(
                start, finish, TimeZoneInfo.FindSystemTimeZoneById(requested.TimeZoneId!), out _, keepWallClock: true)
            : null;
    }

    /// <summary>
    /// The rule and the first day of a series that is being saved: the first day is the first one the rule includes,
    /// and a number of occurrences becomes the date of the last of them.
    /// </summary>
    /// <param name="previous">The day the series started on before the change.</param>
    private RecurrenceRule? Starting(
        ValidationErrors errors,
        RecurrenceRule rule,
        RecurrenceInput? input,
        EventSchedule schedule,
        DateOnly previous,
        out EventSchedule starting)
    {
        var from = schedule.FirstDay;
        if (rule.Frequency == RecurrenceFrequency.Weekly && !rule.CanStartOn(from))
        {
            // A rule on several days, of which one was moved: the series still begins in the week it began in, moved
            // by whole weeks only.
            var days = from.DayNumber - previous.DayNumber;
            from = from.AddDays(-(((days % 7) + 7) % 7));
        }

        var first = rule.FirstStartFrom(from);
        starting = first == schedule.FirstDay ? schedule : schedule.On(first);
        return input is null ? rule : Ending(errors, rule, input, first);
    }

    private RecurrenceRule? Ending(ValidationErrors errors, RecurrenceRule rule, RecurrenceInput input, DateOnly start)
    {
        if (input.End == RecurrenceEnd.After)
        {
            return rule.EndingOn(expander.Days(rule, start, EventSchedule.DateMaximum).Take(input.Count!.Value).Last());
        }

        if (rule.Until < start)
        {
            errors.Add("recurrence.until", "The repeat must not end before it starts.");
            return null;
        }

        return rule;
    }

    private bool Produces(EventSchedule series, RecurrenceRule rule, DateTime key)
    {
        var day = DateOnly.FromDateTime(key);
        return key == series.OccurrenceKey(day) && expander.Days(rule, series.FirstDay, day, day).Contains(day);
    }

    private static RecurrenceRule RuleOf(CalendarEvent series) =>
        ReadRule(series) ?? throw new InvalidOperationException($"The repeat rule of event {series.Id} is not one NEXUS writes.");

    // Null when the rule uses more than NEXUS writes. The day a week starts on changes nothing that NEXUS shows, and
    // Google often names it.
    private static RecurrenceRule? ReadRule(CalendarEvent series)
    {
        var zone = series.IsAllDay ? null : TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId!);
        var text = string.Join(';', series.RecurrenceRule!.Split(';')
            .Where(part => !part.StartsWith("WKST=", StringComparison.OrdinalIgnoreCase)));
        return RecurrenceRule.TryParse(text, zone, out var rule) ? rule : null;
    }

    private static bool Same(RecurrenceRule before, RecurrenceRule? after) =>
        after is not null && before.Frequency == after.Frequency && before.Interval == after.Interval
        && before.Monthly == after.Monthly && before.Until == after.Until && before.Weekdays.SequenceEqual(after.Weekdays);

    private Task<List<CalendarEvent>> ExceptionsAsync(Guid seriesId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.CalendarEvents
            .Where(e => e.OwnerId == ownerId && e.RecurringEventId == seriesId)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Why a change to a Google calendar is refused.</summary>
    private sealed record Refusal(string Code, string Detail, bool Forbidden)
    {
        public ServiceResult<T> As<T>() => Forbidden
            ? new ServiceResult<T>.Forbidden(Code, Detail)
            : new ServiceResult<T>.Conflict(Code, Detail);

        public ServiceResult Plain() => Forbidden
            ? new ServiceResult.Forbidden(Code, Detail)
            : new ServiceResult.Conflict(Code, Detail);
    }

    private static readonly Refusal ReadOnly = new(CalendarRules.ReadOnlyCode, CalendarRules.ReadOnlyMessage, Forbidden: true);

    // A Google calendar's events are changed only when it is chosen, the user allows it, and Google can be reached
    // as that user.
    private async Task<(NexusCalendar? Calendar, Refusal? Refusal)> WritableAsync(
        Guid calendarId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var calendar = await db.Calendars.AsNoTracking()
            .SingleOrDefaultAsync(c => c.OwnerId == ownerId && c.Id == calendarId, cancellationToken);
        if (calendar is not { IsSelected: true, CanModify: true })
        {
            return (null, ReadOnly);
        }

        var connected = await db.CalendarAccounts.AnyAsync(
            a => a.OwnerId == ownerId && a.Id == calendar.AccountId && a.Status == CalendarAccountStatus.Connected,
            cancellationToken);
        return connected
            ? (calendar, null)
            : (null, new Refusal(CalendarRules.ReconnectCode, CalendarRules.ReconnectMessage, Forbidden: false));
    }

    // A series that NEXUS cannot describe is changed in Google only. It can still be deleted whole.
    private static Refusal? Uneditable(CalendarEvent series) =>
        series.RecurrenceRule is null || ReadRule(series) is not null
            ? null
            : new Refusal(CalendarRules.SeriesNotEditableCode, CalendarRules.SeriesNotEditableMessage, Forbidden: false);

    // So that the change does not wait for the next time the account was due.
    private async Task DueNowAsync(NexusCalendar? calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (calendar is null)
        {
            return;
        }

        await db.CalendarAccounts
            .Where(a => a.OwnerId == calendar.OwnerId && a.Id == calendar.AccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.NextSyncUtc, now), cancellationToken);
    }

    // A single event or a series. An occurrence's own row is reached through its series.
    private Task<CalendarEvent?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.CalendarEvents.SingleOrDefaultAsync(
            e => e.OwnerId == ownerId && e.Id == id && e.RecurringEventId == null, cancellationToken);
    }

    /// <summary>
    /// The events and occurrences in a range: single events and changed occurrences by their own times, and the other
    /// occurrences of each series worked out from its rule. Nothing is stored for those.
    /// </summary>
    private async Task<List<CalendarItem>> EventItemsAsync(
        Guid ownerId,
        List<Guid> unchosen,
        Marks marks,
        DateTimeOffset start,
        DateTimeOffset end,
        DateOnly fromDay,
        DateOnly toDay,
        int limit,
        CancellationToken cancellationToken)
    {
        var events = db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && !unchosen.Contains(e.CalendarId));
        var own = events.Where(e => e.RecurrenceRule == null && e.Status == EventStatus.Confirmed);

        var rows = await own
            .Where(e => e.IsAllDay && e.StartDate < toDay && e.EndDate > fromDay)
            .OrderBy(e => e.StartDate).ThenBy(e => e.Id)
            .Take(limit)
            .Select(e => new EventRow(e, EF.Property<uint>(e, ConcurrencyToken.ColumnName)))
            .ToListAsync(cancellationToken);
        rows.AddRange(await own
            .Where(e => !e.IsAllDay && e.StartUtc < end
                && (e.EndUtc > start || (e.EndUtc == start && e.StartUtc == start)))
            .OrderBy(e => e.StartUtc).ThenBy(e => e.Id)
            .Take(limit)
            .Select(e => new EventRow(e, EF.Property<uint>(e, ConcurrencyToken.ColumnName)))
            .ToListAsync(cancellationToken));

        var series = await events
            .Where(e => e.RecurrenceRule != null
                && (e.RecurrenceUntilUtc == null || e.RecurrenceUntilUtc > start)
                && (e.IsAllDay ? e.StartDate < toDay : e.StartUtc < end))
            .OrderBy(e => e.Id)
            .Select(e => new EventRow(e, EF.Property<uint>(e, ConcurrencyToken.ColumnName)))
            .ToListAsync(cancellationToken);

        // A changed occurrence carries its series' version, which may not be among the series read above.
        var versions = series.ToDictionary(row => row.Event.Id, row => row.Version);
        var missing = rows
            .Where(row => row.Event.RecurringEventId is { } id && !versions.ContainsKey(id))
            .Select(row => row.Event.RecurringEventId!.Value)
            .Distinct()
            .ToList();
        if (missing.Count > 0)
        {
            var found = await events
                .Where(e => missing.Contains(e.Id))
                .Select(e => new { e.Id, Version = EF.Property<uint>(e, ConcurrencyToken.ColumnName) })
                .ToListAsync(cancellationToken);
            found.ForEach(row => versions[row.Id] = row.Version);
        }

        var items = rows.Select(row => row.Event.RecurringEventId is { } seriesId
            ? ToItem(row.Event, row.Event.Schedule, seriesId, versions[seriesId], marks) with
            {
                IsRecurring = true,
                IsException = true,
                OccurrenceStart = row.Event.OriginalStartLocal,
            }
            : ToItem(row.Event, row.Event.Schedule, row.Event.Id, row.Version, marks)).ToList();

        var seriesIds = series.Select(row => row.Event.Id).ToList();
        var replaced = (await events
                .Where(e => e.RecurringEventId != null && seriesIds.Contains(e.RecurringEventId.Value))
                .Select(e => new { e.RecurringEventId, e.OriginalStartLocal })
                .ToListAsync(cancellationToken))
            // By date: there is one occurrence of a series on a day, and its time can be read differently when the
            // clocks change.
            .Select(e => (e.RecurringEventId!.Value, DateOnly.FromDateTime(e.OriginalStartLocal!.Value)))
            .ToHashSet();

        foreach (var row in series)
        {
            var schedule = row.Event.Schedule;
            // An occurrence that started before the range can still reach into it.
            var length = schedule.IsAllDay
                ? schedule.EndDate!.Value.DayNumber - schedule.StartDate!.Value.DayNumber
                : (schedule.EndUtc!.Value - schedule.StartUtc!.Value).Days + 1;
            var earliest = fromDay.AddDays(-length - 1);
            var days = row.Event.Origin == EventOrigin.Google
                ? ProviderSeries.Days(expander, row.Event, earliest, toDay.AddDays(1))
                : expander.Days(RuleOf(row.Event), schedule.FirstDay, toDay.AddDays(1), earliest);
            var expandable = days is not null;
            foreach (var day in days ?? [schedule.FirstDay])
            {
                if (replaced.Contains((row.Event.Id, day)))
                {
                    continue;
                }

                var occurrence = expandable ? schedule.On(day) : schedule;
                var inRange = occurrence.IsAllDay
                    ? occurrence.StartDate < toDay && occurrence.EndDate > fromDay
                    : occurrence.StartUtc < end && occurrence.EndUtc >= start;
                if (inRange)
                {
                    var item = ToItem(row.Event, occurrence, row.Event.Id, row.Version, marks);
                    items.Add(item with
                    {
                        // A series NEXUS cannot describe is changed in Google only.
                        Editable = item.Editable && Uneditable(row.Event) is null,
                        IsRecurring = true,
                        NotExpandable = !expandable,
                        OccurrenceStart = schedule.OccurrenceKey(day),
                    });
                }
            }

            if (items.Count > limit * 2)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>What an event entry says besides its own content.</summary>
    private sealed record Marks(HashSet<Guid> Writable, SendStates Sending);

    private static CalendarItem ToItem(CalendarEvent row, EventSchedule schedule, Guid id, uint version, Marks marks) =>
        new(
            CalendarItemKind.Event, id, row.CalendarId, row.Title, schedule.IsAllDay,
            schedule.StartDate, schedule.EndDate, schedule.StartUtc, schedule.EndUtc, schedule.TimeZoneId,
            ConcurrencyToken.Format(version))
        {
            Origin = row.Origin,
            Editable = row.Origin == EventOrigin.Nexus || marks.Writable.Contains(row.CalendarId),
            Send = marks.Sending.Of(row.Id, id).State,
        };

    private sealed record EventRow(CalendarEvent Event, uint Version);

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
        var missing = Enum.GetValues<CalendarKind>()
            .Except([CalendarKind.Google])
            .Except(rows.Select(row => row.Calendar.Kind))
            .ToList();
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
            ConcurrencyToken.Format(version))
        {
            IsSelected = calendar.IsSelected,
            CanModify = calendar.CanModify,
            AccessRole = calendar.AccessRole,
        };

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
            adjustments ?? new HashSet<LocalTimeAdjustment>())
        {
            WebLink = calendarEvent.ExternalWebLink,
            GuestCount = calendarEvent.GuestCount,
            IsRecurring = calendarEvent.RecurrenceRule is not null,
        };

    private sealed record CalendarRow(NexusCalendar Calendar, uint Version);
}
