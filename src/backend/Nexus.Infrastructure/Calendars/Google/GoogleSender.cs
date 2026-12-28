using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Sends the outbox of one account to Google, as that account's owner. Before anything is changed or deleted the
/// event is read, so that a change made at Google meanwhile is seen: the later of the two wins, and the user is told.
/// Every step can be repeated after a run that was cut off.
/// </summary>
internal sealed class GoogleSender(
    NexusDbContext db, TimeProvider time, IGoogleCalendarClient google, ILogger logger, Guid ownerId, string accessToken)
{
    public const int AttemptsMax = 10;

    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>Returns the failure that stopped or delayed something, or null when everything due was settled.</summary>
    public async Task<GoogleFailure?> SendAsync(Guid accountId, Func<Task> extendLease, CancellationToken cancellationToken)
    {
        var now = time.GetStorableUtcNow();
        var due = await db.CalendarSyncOperations.AsNoTracking()
            .Where(o => o.OwnerId == ownerId && o.AccountId == accountId && o.State == SyncOperationState.Pending
                && o.NextAttemptUtc <= now)
            .OrderBy(o => o.RequestedUtc).ThenBy(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        // A change that waits for another in the same batch is taken after it.
        var left = new Queue<Guid>(due);
        var untouched = 0;
        GoogleFailure? failure = null;
        while (left.Count > 0 && untouched <= left.Count)
        {
            var id = left.Dequeue();
            db.ChangeTracker.Clear();
            var operation = await db.CalendarSyncOperations.SingleOrDefaultAsync(
                o => o.OwnerId == ownerId && o.Id == id && o.State == SyncOperationState.Pending, cancellationToken);
            if (operation is null)
            {
                continue;
            }

            if (await BlockedAsync(operation, cancellationToken))
            {
                left.Enqueue(id);
                untouched++;
                continue;
            }

            untouched = 0;
            await extendLease();
            operation.Attempt();
            try
            {
                // Recorded before the call, so that a deletion knows Google may already have been asked.
                await db.SaveChangesAsync(cancellationToken);
                await OneAsync(operation, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The event or the change was altered while it was being sent. It is taken up again next time.
                logger.LogInformation("A change for operation {OperationId} crossed another and will be repeated.", id);
            }
            catch (GoogleApiException exception)
            {
                failure = exception.Failure;
                db.ChangeTracker.Clear();
                await FailedAsync(id, exception.Failure, cancellationToken);
                if (exception.Failure == GoogleFailure.RateLimited)
                {
                    break;
                }
            }
        }

        db.ChangeTracker.Clear();
        return failure;
    }

    private Task<bool> BlockedAsync(CalendarSyncOperation operation, CancellationToken cancellationToken) =>
        db.CalendarSyncOperations.AnyAsync(
            o => o.OwnerId == ownerId && o.AccountId == operation.AccountId && o.Id != operation.Id
                && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed)
                && (o.ExternalEventId == operation.AfterExternalEventId
                    || (o.ExternalEventId == operation.ExternalEventId
                        && (o.RequestedUtc < operation.RequestedUtc
                            || (o.RequestedUtc == operation.RequestedUtc && o.Id.CompareTo(operation.Id) < 0)))),
            cancellationToken);

    private async Task OneAsync(CalendarSyncOperation operation, CancellationToken cancellationToken)
    {
        var calendar = await db.Calendars.SingleAsync(
            c => c.OwnerId == ownerId && c.Id == operation.CalendarId, cancellationToken);
        if (operation.Kind == SyncOperationKind.Delete)
        {
            await DeleteAsync(operation, calendar, cancellationToken);
            return;
        }

        var row = await db.CalendarEvents.SingleOrDefaultAsync(
            e => e.OwnerId == ownerId && e.Id == operation.EventId, cancellationToken);
        if (row is null)
        {
            operation.Cancel(time.GetStorableUtcNow());
            return;
        }

        switch (operation.Kind)
        {
            case SyncOperationKind.Create:
                await CreateAsync(operation, calendar, row, cancellationToken);
                break;
            case SyncOperationKind.Update:
                await UpdateAsync(operation, calendar, row, cancellationToken);
                break;
            default:
                await OccurrenceAsync(operation, calendar, row, cancellationToken);
                break;
        }
    }

    private async Task CreateAsync(
        CalendarSyncOperation operation, NexusCalendar calendar, CalendarEvent row, CancellationToken cancellationToken)
    {
        var write = Write(row, SyncFields.All) with { Id = row.ExternalEventId };
        GoogleEvent result;
        try
        {
            result = await google.InsertEventAsync(accessToken, calendar.ExternalCalendarId!, write, cancellationToken);
        }
        catch (GoogleApiException exception) when (exception.Failure == GoogleFailure.Duplicate)
        {
            // An earlier attempt reached Google. What it created is brought up to date, and nothing is created twice.
            var existing = await google.GetEventAsync(
                accessToken, calendar.ExternalCalendarId!, row.ExternalEventId!, cancellationToken);
            if (existing is null || existing.Status == GoogleEvent.Cancelled)
            {
                // The identifier is used up. Another is chosen, and the event is created on the next run.
                Rename(operation, row, GoogleOutbox.NewId());
                operation.Postpone("duplicate_identifier", time.GetStorableUtcNow());
                return;
            }

            result = await google.PatchEventAsync(
                accessToken, calendar.ExternalCalendarId!, existing.Id, Write(row, SyncFields.All), existing.Etag,
                cancellationToken);
        }

        await SentAsync(operation, row, result, cancellationToken);
    }

    private async Task UpdateAsync(
        CalendarSyncOperation operation, NexusCalendar calendar, CalendarEvent row, CancellationToken cancellationToken)
    {
        var current = await google.GetEventAsync(
            accessToken, calendar.ExternalCalendarId!, operation.ExternalEventId, cancellationToken);
        var now = time.GetStorableUtcNow();
        if (current is null || current.Status == GoogleEvent.Cancelled)
        {
            if (current?.Updated is { } deleted && deleted <= operation.RequestedUtc)
            {
                // The change here is the later one: the event is created again, under a new identifier.
                Notice(SyncNoticeKind.ProviderChangeReplaced, calendar, row.Title);
                Rename(operation, row, GoogleOutbox.NewId());
                var created = await google.InsertEventAsync(
                    accessToken, calendar.ExternalCalendarId!, Write(row, SyncFields.All) with { Id = row.ExternalEventId },
                    cancellationToken);
                await SentAsync(operation, row, created, cancellationToken);
                return;
            }

            // Google deleted it, later or at an unknown time: it stays deleted.
            Notice(SyncNoticeKind.EditReplacedByProvider, calendar, row.Title);
            await CancelAllAsync(operation.ExternalEventId, now, cancellationToken);
            db.CalendarEvents.Remove(row);
            return;
        }

        if (current.Etag != row.ExternalEtag)
        {
            if (current.Updated > operation.RequestedUtc)
            {
                Notice(SyncNoticeKind.EditReplacedByProvider, calendar, row.Title);
                await CancelAllAsync(operation.ExternalEventId, now, cancellationToken);
                Take(row, current);
                return;
            }

            Notice(SyncNoticeKind.ProviderChangeReplaced, calendar, row.Title);
        }

        var result = await google.PatchEventAsync(
            accessToken, calendar.ExternalCalendarId!, current.Id, Write(row, operation.Fields), current.Etag,
            cancellationToken);
        await SentAsync(operation, row, result, cancellationToken);
    }

    private async Task DeleteAsync(
        CalendarSyncOperation operation, NexusCalendar calendar, CancellationToken cancellationToken)
    {
        var current = await google.GetEventAsync(
            accessToken, calendar.ExternalCalendarId!, operation.ExternalEventId, cancellationToken);
        var now = time.GetStorableUtcNow();
        if (current is null || current.Status == GoogleEvent.Cancelled)
        {
            operation.Done(now);
            return;
        }

        // An occurrence that goes because its series was cut short is not a conflict with anything.
        if (operation.AfterExternalEventId is null && current.Etag != operation.Etag)
        {
            Notice(SyncNoticeKind.DeleteReplaced, calendar, operation.EventTitle);
            if (current.Updated > operation.RequestedUtc)
            {
                // Changed at Google after it was deleted here: it comes back.
                await RestoreAsync(calendar, current, cancellationToken);
                operation.Cancel(now);
                return;
            }
        }

        try
        {
            await google.DeleteEventAsync(
                accessToken, calendar.ExternalCalendarId!, current.Id, current.Etag, cancellationToken);
        }
        catch (GoogleApiException exception)
            when (exception.Failure is GoogleFailure.NotFound or GoogleFailure.SyncTokenExpired)
        {
            // Already gone.
        }

        operation.Done(now);
        if (current.Recurrence.Count > 0)
        {
            await ReadAgainAsync(calendar.Id, cancellationToken);
        }
    }

    private async Task OccurrenceAsync(
        CalendarSyncOperation operation, NexusCalendar calendar, CalendarEvent row, CancellationToken cancellationToken)
    {
        var series = await db.CalendarEvents.AsNoTracking().SingleOrDefaultAsync(
            e => e.OwnerId == ownerId && e.Id == row.RecurringEventId, cancellationToken);
        var now = time.GetStorableUtcNow();
        var instance = series is null
            ? null
            : await google.FindInstanceAsync(
                accessToken, calendar.ExternalCalendarId!, series.ExternalEventId!,
                OriginalStart(series, row.OriginalStartLocal!.Value), cancellationToken);
        var remove = operation.Kind == SyncOperationKind.InstanceDelete;
        if (instance is null)
        {
            // Google's series no longer has this occurrence.
            Notice(SyncNoticeKind.EditReplacedByProvider, calendar, row.Title);
            db.CalendarEvents.Remove(row);
            operation.Cancel(now);
            return;
        }

        Rename(operation, row, instance.Id);
        var gone = instance.Status == GoogleEvent.Cancelled;
        if (gone && remove)
        {
            operation.Done(now);
            return;
        }

        var changed = gone || (row.ExternalEtag is null ? instance.Updated > operation.RequestedUtc : instance.Etag != row.ExternalEtag);
        if (changed && instance.Updated > operation.RequestedUtc)
        {
            Notice(SyncNoticeKind.EditReplacedByProvider, calendar, row.Title);
            if (gone)
            {
                row.Cancel(now);
            }
            else
            {
                Take(row, instance);
            }

            operation.Cancel(now);
            return;
        }

        if (changed && row.ExternalEtag is not null)
        {
            Notice(SyncNoticeKind.ProviderChangeReplaced, calendar, row.Title);
        }

        if (remove)
        {
            await google.DeleteEventAsync(
                accessToken, calendar.ExternalCalendarId!, instance.Id, instance.Etag, cancellationToken);
            operation.Done(now);
            return;
        }

        var write = Write(row, operation.Fields) with { Status = gone ? "confirmed" : null };
        var result = await google.PatchEventAsync(
            accessToken, calendar.ExternalCalendarId!, instance.Id, write, instance.Etag, cancellationToken);
        await SentAsync(operation, row, result, cancellationToken);
    }

    // Google has the change. That is recorded first and whatever else is going on, so that the next change to the
    // event is not taken for one made at Google.
    private async Task SentAsync(
        CalendarSyncOperation operation, CalendarEvent row, GoogleEvent result, CancellationToken cancellationToken)
    {
        var etag = result.Etag;
        var updated = result.Updated?.ToUniversalTime();
        var externalId = result.Id;
        await db.CalendarEvents
            .Where(e => e.OwnerId == ownerId && e.Id == row.Id)
            .ExecuteUpdateAsync(
                set => set.SetProperty(e => e.ExternalEtag, etag).SetProperty(e => e.ExternalUpdatedUtc, updated)
                    .SetProperty(e => e.ExternalEventId, externalId),
                cancellationToken);
        await db.CalendarSyncOperations
            .Where(o => o.OwnerId == ownerId && o.Id != operation.Id && o.ExternalEventId == externalId
                && o.State == SyncOperationState.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.Etag, etag), cancellationToken);

        var later = await db.CalendarSyncOperations.AnyAsync(
            o => o.OwnerId == ownerId && o.Id != operation.Id && o.ExternalEventId == externalId
                && o.State == SyncOperationState.Pending,
            cancellationToken);
        // The row changed underneath, so it is read again before Google's form of it is taken.
        await db.Entry(row).ReloadAsync(cancellationToken);
        if (!later)
        {
            Take(row, result);
        }

        operation.Done(time.GetStorableUtcNow());
        if (row.RecurrenceRule is not null || operation.Fields.HasFlag(SyncFields.Recurrence) && operation.Kind == SyncOperationKind.Update)
        {
            // A change to a series can change its occurrences at Google in ways only a full read shows.
            await ReadAgainAsync(row.CalendarId, cancellationToken);
        }
    }

    // What Google holds, on the row.
    private void Take(CalendarEvent row, GoogleEvent source)
    {
        if (GoogleEventMirror.Schedule(source, row.TimeZoneId) is not { } schedule)
        {
            return;
        }

        GoogleEventMirror.Apply(
            row, row.RecurringEventId is null ? source : source with { Recurrence = [] }, schedule, time.GetStorableUtcNow());
    }

    private async Task RestoreAsync(NexusCalendar calendar, GoogleEvent source, CancellationToken cancellationToken)
    {
        var now = time.GetStorableUtcNow();
        if (GoogleEventMirror.Schedule(source, null) is not { } schedule
            || await db.CalendarEvents.AnyAsync(
                e => e.OwnerId == ownerId && e.CalendarId == calendar.Id && e.ExternalEventId == source.Id, cancellationToken))
        {
            return;
        }

        var row = CalendarEvent.CreateMirror(ownerId, calendar.Id, source.Id, now);
        GoogleEventMirror.Apply(row, source, schedule, now);
        db.CalendarEvents.Add(row);
        if (source.Recurrence.Count > 0)
        {
            await ReadAgainAsync(calendar.Id, cancellationToken);
        }
    }

    private async Task ReadAgainAsync(Guid calendarId, CancellationToken cancellationToken)
    {
        var state = await db.ExternalCalendarSyncStates
            .SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.CalendarId == calendarId, cancellationToken);
        state?.Restart();
    }

    private async Task CancelAllAsync(string externalId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var operations = await db.CalendarSyncOperations
            .Where(o => o.OwnerId == ownerId && (o.ExternalEventId == externalId || o.AfterExternalEventId == externalId)
                && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed))
            .ToListAsync(cancellationToken);
        operations.ForEach(o => o.Cancel(now));
    }

    private void Rename(CalendarSyncOperation operation, CalendarEvent row, string externalId)
    {
        row.Identify(externalId);
        operation.Rename(externalId);
    }

    private void Notice(SyncNoticeKind kind, NexusCalendar calendar, string subject) =>
        db.CalendarSyncNotices.Add(CalendarSyncNotice.About(ownerId, kind, calendar.Id, subject, time.GetStorableUtcNow()));

    private async Task FailedAsync(Guid operationId, GoogleFailure failure, CancellationToken cancellationToken)
    {
        var operation = await db.CalendarSyncOperations.SingleOrDefaultAsync(
            o => o.OwnerId == ownerId && o.Id == operationId && o.State == SyncOperationState.Pending, cancellationToken);
        if (operation is null)
        {
            return;
        }

        var calendar = await db.Calendars.SingleAsync(
            c => c.OwnerId == ownerId && c.Id == operation.CalendarId, cancellationToken);
        var now = time.GetStorableUtcNow();
        var refused = failure is GoogleFailure.Forbidden or GoogleFailure.Rejected;
        if (!refused && operation.Attempts < AttemptsMax)
        {
            // Longer each time, and spread out so that many changes do not all return together.
            var wait = TimeSpan.FromTicks(Math.Min(
                FirstWait.Ticks << Math.Min(operation.Attempts - 1, 16), LongestWait.Ticks));
            operation.Postpone(
                failure.ToString().ToLower(CultureInfo.InvariantCulture),
                failure == GoogleFailure.Changed ? now : now + wait * (0.8 + Random.Shared.NextDouble() * 0.4));
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (failure == GoogleFailure.Forbidden)
        {
            calendar.Allow(false, now);
        }

        Notice(SyncNoticeKind.WriteFailed, calendar, operation.EventTitle);
        if (operation.Kind == SyncOperationKind.Delete)
        {
            // There is no row to show the failure on. The event stays at Google, and comes back with the next read.
            operation.Cancel(now);
            await ReadAgainAsync(calendar.Id, cancellationToken);
        }
        else
        {
            operation.Fail(failure == GoogleFailure.Forbidden ? "calendar_read_only" : "google_refused", now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The parts of a row that are sent.</summary>
    private static GoogleEventWrite Write(CalendarEvent row, SyncFields fields)
    {
        var write = new GoogleEventWrite
        {
            Summary = fields.HasFlag(SyncFields.Title) ? row.Title : null,
            Description = fields.HasFlag(SyncFields.Description) ? row.Description ?? string.Empty : null,
            Location = fields.HasFlag(SyncFields.Location) ? row.Location ?? string.Empty : null,
        };
        if (fields.HasFlag(SyncFields.Schedule))
        {
            write = write with { Start = Time(row, row.StartDate, row.StartUtc), End = Time(row, row.EndDate, row.EndUtc) };
        }

        if (fields.HasFlag(SyncFields.Recurrence) && row.RecurringEventId is null)
        {
            write = write with
            {
                Recurrence = row.RecurrenceRule is null
                    ? []
                    :
                    [
                        $"RRULE:{row.RecurrenceRule}",
                        .. (row.RecurrenceExtra ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries),
                    ],
            };
        }

        return write;
    }

    private static GoogleEventTime Time(CalendarEvent row, DateOnly? date, DateTimeOffset? instant) =>
        row.IsAllDay
            ? new GoogleEventTime(date, null, null)
            : new GoogleEventTime(
                null,
                TimeZones.TryFind(row.TimeZoneId, out var zone) ? TimeZoneInfo.ConvertTime(instant!.Value, zone) : instant,
                row.TimeZoneId);

    private static GoogleEventTime OriginalStart(CalendarEvent series, DateTime originalStart) =>
        series.IsAllDay || !TimeZones.TryFind(series.TimeZoneId, out var zone)
            ? new GoogleEventTime(DateOnly.FromDateTime(originalStart), null, null)
            : new GoogleEventTime(
                null, TimeZoneInfo.ConvertTime(ZonedTime.Resolve(originalStart, zone).Utc, zone), series.TimeZoneId);
}
