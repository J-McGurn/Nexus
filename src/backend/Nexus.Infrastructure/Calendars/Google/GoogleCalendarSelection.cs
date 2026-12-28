using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>The current user's choice among the calendars of the connected account.</summary>
public sealed class GoogleCalendarSelection(NexusDbContext db, ICurrentUser currentUser, TimeProvider time)
    : IGoogleCalendarSelection
{
    public async Task<IReadOnlyList<GoogleCalendarModel>> ListAsync(CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var calendars = await db.Calendars.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && c.Kind == CalendarKind.Google)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new { Calendar = c, Version = EF.Property<uint>(c, ConcurrencyToken.ColumnName) })
            .ToListAsync(cancellationToken);
        var states = await db.ExternalCalendarSyncStates.AsNoTracking()
            .Where(s => s.OwnerId == ownerId)
            .ToDictionaryAsync(s => s.CalendarId, cancellationToken);
        return [.. calendars.Select(row => ToModel(row.Calendar, states.GetValueOrDefault(row.Calendar.Id), row.Version))];
    }

    public async Task<ServiceResult<GoogleCalendarModel>> SelectAsync(
        Guid calendarId, bool? isSelected, bool? canModify, string? version, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        if (isSelected is null && canModify is null)
        {
            errors.Add("isSelected", "Say whether the calendar is shown.");
        }

        var expected = TextRules.RequireVersion(errors, version);
        if (errors.HasErrors)
        {
            return new ServiceResult<GoogleCalendarModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var calendar = await db.Calendars.SingleOrDefaultAsync(
            c => c.OwnerId == ownerId && c.Id == calendarId && c.Kind == CalendarKind.Google, cancellationToken);
        if (calendar is null)
        {
            return new ServiceResult<GoogleCalendarModel>.NotFound();
        }

        var entry = db.Entry(calendar);
        if (ConcurrencyToken.Read(entry) != expected)
        {
            return new ServiceResult<GoogleCalendarModel>.Conflict();
        }

        if (canModify == true && !NexusCalendar.RoleAllowsChanges(calendar.AccessRole))
        {
            errors.Add("canModify", "You can only read this calendar in Google, so NEXUS cannot change it.");
            return new ServiceResult<GoogleCalendarModel>.Invalid(errors.ToDictionary());
        }

        ConcurrencyToken.SetExpected(entry, expected);
        var now = time.GetStorableUtcNow();
        var state = await db.ExternalCalendarSyncStates
            .SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.CalendarId == calendarId, cancellationToken);
        if (canModify is { } allowed)
        {
            calendar.Allow(allowed, now);
        }

        var choosing = isSelected is { } wanted && wanted != calendar.IsSelected;
        if (choosing)
        {
            // In either direction the next read is a full one: a run that was under way when the calendar was
            // unchosen may have moved the sync token on past events that are no longer mirrored.
            state?.Restart();
            calendar.Select(isSelected!.Value, now);
            if (!isSelected.Value)
            {
                // The mirror goes, with what was still to be sent, and nothing at Google changes.
                db.CalendarSyncOperations.RemoveRange(await db.CalendarSyncOperations
                    .Where(o => o.OwnerId == ownerId && o.CalendarId == calendarId)
                    .ToListAsync(cancellationToken));
                db.CalendarEvents.RemoveRange(await db.CalendarEvents
                    .Where(e => e.OwnerId == ownerId && e.CalendarId == calendarId)
                    .ToListAsync(cancellationToken));
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<GoogleCalendarModel>.Conflict();
        }

        // The next run reads a calendar newly chosen, or stops the channel of one no longer read.
        if (choosing)
        {
            await db.CalendarAccounts
                .Where(a => a.OwnerId == ownerId && a.Id == calendar.AccountId)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.NextSyncUtc, now), cancellationToken);
        }

        return new ServiceResult<GoogleCalendarModel>.Ok(ToModel(calendar, state, ConcurrencyToken.Read(entry)));
    }

    private static GoogleCalendarModel ToModel(NexusCalendar calendar, ExternalCalendarSyncState? state, uint version) =>
        new(
            calendar.Id,
            calendar.Name,
            calendar.AccessRole ?? "reader",
            calendar.IsSelected,
            state?.Status != SyncStatus.Unavailable,
            state?.LastErrorCode,
            state?.LastSuccessfulSyncUtc,
            ConcurrencyToken.Format(version))
        {
            CanModify = calendar.CanModify,
        };
}
