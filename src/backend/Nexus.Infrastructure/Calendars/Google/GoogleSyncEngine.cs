using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Ownership;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Reads Google into the current user's mirrored calendars. It runs as the account's owner, so every query and save
/// goes through the ownership checks. A lease on the account keeps two runs apart, every step is safe to repeat, and
/// a calendar's sync token is moved on only after all of its pages have been applied.
/// </summary>
public sealed class GoogleSyncEngine(
    NexusDbContext db,
    ICurrentUser currentUser,
    TimeProvider time,
    IGoogleCalendarClient google,
    ITokenProtector protector,
    IOptions<CalendarPushOptions> push,
    ILogger<GoogleSyncEngine> logger)
    : ICalendarSyncEngine
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan LimitedInterval = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan FullReadEvery = TimeSpan.FromHours(24);
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan CompletedKeptFor = TimeSpan.FromDays(7);

    public Task MakeDueAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var now = time.GetStorableUtcNow();
        return db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.NextSyncUtc, now), cancellationToken);
    }

    public async Task<SyncOutcome> SyncAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var started = time.GetStorableUtcNow();
        if (!google.IsConfigured || !protector.IsConfigured || !await ClaimAsync(ownerId, accountId, started, cancellationToken))
        {
            return SyncOutcome.Skipped;
        }

        var outcome = SyncOutcome.Failed;
        string? error = "sync_failed";
        try
        {
            (outcome, error) = await RunAsync(ownerId, accountId, cancellationToken);
        }
        catch (GoogleApiException exception)
        {
            error = Code(exception.Failure);
        }
        catch (DbUpdateException exception)
        {
            // For example the account was disconnected, or a calendar unchosen, while it was being read.
            logger.LogWarning("Sync of account {AccountId} could not save: {Failure}.", accountId, exception.GetType().Name);
            error = "save_failed";
        }
        finally
        {
            db.ChangeTracker.Clear();
            await FinishAsync(ownerId, accountId, started, outcome, error, CancellationToken.None);
        }

        logger.LogInformation("Sync of account {AccountId} ended: {Outcome} {ErrorCode}.", accountId, outcome, error);
        return outcome;
    }

    private async Task<(SyncOutcome, string?)> RunAsync(Guid ownerId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = await db.CalendarAccounts.SingleAsync(a => a.OwnerId == ownerId && a.Id == accountId, cancellationToken);
        string accessToken;
        try
        {
            var refreshToken = protector.Unprotect(account.RefreshToken, ownerId, SecretPurpose.RefreshToken);
            if (account.TokenKeyId != protector.CurrentKeyId)
            {
                // The key has been replaced: the token is encrypted again under the new one.
                account.Store(protector.Protect(refreshToken, ownerId, SecretPurpose.RefreshToken));
                await db.SaveChangesAsync(cancellationToken);
            }

            accessToken = await google.RefreshAccessTokenAsync(refreshToken, cancellationToken);
        }
        catch (GoogleApiException exception) when (exception.Failure == GoogleFailure.InvalidGrant)
        {
            return (SyncOutcome.NeedsReconnection, "invalid_grant");
        }
        catch (SecretUnreadableException)
        {
            return (SyncOutcome.NeedsReconnection, "token_unreadable");
        }

        var listed = await google.ListCalendarsAsync(accessToken, cancellationToken);
        await GoogleCalendarList.ApplyAsync(db, ownerId, accountId, listed, time.GetStorableUtcNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // What was changed here goes first, so that the read that follows already has it.
        var sender = new GoogleSender(db, time, google, logger, ownerId, accessToken);
        var unsent = await sender.SendAsync(accountId, () => ExtendAsync(ownerId, accountId, cancellationToken), cancellationToken);
        string? error = unsent is { } problem ? Code(problem) : null;
        if (unsent == GoogleFailure.RateLimited)
        {
            return (SyncOutcome.Failed, error);
        }

        var calendars = await db.Calendars.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && c.AccountId == accountId && c.IsSelected)
            .OrderBy(c => c.SortOrder)
            .ToListAsync(cancellationToken);
        foreach (var calendar in calendars)
        {
            var state = await StateAsync(ownerId, calendar.Id, cancellationToken);
            if (state.Status == SyncStatus.Unavailable)
            {
                continue;
            }

            await ExtendAsync(ownerId, accountId, cancellationToken);
            try
            {
                await ReadAsync(accessToken, calendar, state, cancellationToken);
            }
            catch (GoogleApiException exception)
            {
                error = Code(exception.Failure);
                db.ChangeTracker.Clear();
                state = await StateAsync(ownerId, calendar.Id, cancellationToken);
                state.Failed(
                    exception.Failure is GoogleFailure.Forbidden or GoogleFailure.Rejected ? SyncStatus.Failed : SyncStatus.Retrying,
                    error,
                    time.GetStorableUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                if (exception.Failure == GoogleFailure.RateLimited)
                {
                    break;
                }
            }

            db.ChangeTracker.Clear();
        }

        await new GoogleChannels(db, time, google, push.Value, logger, ownerId, accessToken)
            .KeepAsync(accountId, cancellationToken);
        return (error is null ? SyncOutcome.Completed : SyncOutcome.Failed, error);
    }

    private async Task ReadAsync(
        string accessToken, NexusCalendar calendar, ExternalCalendarSyncState state, CancellationToken cancellationToken)
    {
        var full = state.SyncToken is null
            || state.LastFullSyncUtc is not { } last || time.GetUtcNow() - last >= FullReadEvery;
        try
        {
            await ReadPagesAsync(accessToken, calendar, state, full, cancellationToken);
        }
        catch (GoogleApiException exception) when (exception.Failure == GoogleFailure.SyncTokenExpired && !full)
        {
            await ReadPagesAsync(accessToken, calendar, state, full: true, cancellationToken);
        }
    }

    private async Task ReadPagesAsync(
        string accessToken,
        NexusCalendar calendar,
        ExternalCalendarSyncState state,
        bool full,
        CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // An event with a change still to be sent, or refused, is left as the user made it until that is settled.
        var held = (await db.CalendarSyncOperations.AsNoTracking()
                .Where(o => o.OwnerId == calendar.OwnerId && o.CalendarId == calendar.Id
                    && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed))
                .Select(o => o.ExternalEventId)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        // Occurrences are applied after every page, so that their series is there whatever order they came in.
        var instances = new List<GoogleEvent>();
        var zone = (string?)null;
        var page = (string?)null;
        var next = (string?)null;
        do
        {
            var result = await google.ListEventsAsync(
                accessToken, calendar.ExternalCalendarId!, full ? null : state.SyncToken, page, cancellationToken);
            zone = result.TimeZone ?? zone;
            instances.AddRange(result.Items.Where(item => item.RecurringEventId is not null && !held.Contains(item.Id)));
            var own = result.Items
                .Where(item => item.RecurringEventId is null && !held.Contains(item.Id))
                // The same event twice in a page: the later one is the newer.
                .GroupBy(item => item.Id, StringComparer.Ordinal)
                .Select(group => group.Last())
                .ToList();
            seen.UnionWith(result.Items.Select(item => item.Id));
            await ApplyAsync(calendar, own, zone, full, cancellationToken);
            page = result.NextPageToken;
            next = result.NextSyncToken;
        }
        while (page is not null);

        await ApplyInstancesAsync(calendar, instances, zone, cancellationToken);

        if (full)
        {
            // What the provider no longer returns is gone.
            var gone = (await db.CalendarEvents
                    .Where(e => e.OwnerId == calendar.OwnerId && e.CalendarId == calendar.Id)
                    .Select(e => new { e.Id, e.ExternalEventId })
                    .ToListAsync(cancellationToken))
                .Where(row => !seen.Contains(row.ExternalEventId!) && !held.Contains(row.ExternalEventId!))
                .Select(row => row.Id)
                .ToList();
            if (gone.Count > 0)
            {
                db.CalendarEvents.RemoveRange(await db.CalendarEvents
                    .Where(e => e.OwnerId == calendar.OwnerId && gone.Contains(e.Id))
                    .ToListAsync(cancellationToken));
            }
        }

        state.Completed(next, full, time.GetStorableUtcNow());
        db.ExternalCalendarSyncStates.Update(state);
        await db.SaveChangesAsync(cancellationToken);
    }

    // One page is one save, and so one transaction.
    private async Task ApplyAsync(
        NexusCalendar calendar,
        IReadOnlyList<GoogleEvent> events,
        string? zone,
        bool full,
        CancellationToken cancellationToken)
    {
        var rows = await RowsAsync(calendar, events.Select(e => e.Id), cancellationToken);
        var now = time.GetStorableUtcNow();
        foreach (var source in events)
        {
            rows.TryGetValue(source.Id, out var row);
            var schedule = source.Status == GoogleEvent.Cancelled ? null : GoogleEventMirror.Schedule(source, zone);
            if (schedule is null)
            {
                // Deleted, or no longer something the calendar can show.
                if (row is not null)
                {
                    db.CalendarEvents.Remove(row);
                }

                continue;
            }

            if (row is not null && !full && row.ExternalUpdatedUtc is { } held && source.Updated <= held)
            {
                continue;
            }

            if (row is null)
            {
                row = CalendarEvent.CreateMirror(calendar.OwnerId, calendar.Id, source.Id, now);
                GoogleEventMirror.Apply(row, source, schedule, now);
                db.CalendarEvents.Add(row);
            }
            else
            {
                GoogleEventMirror.Apply(row, source, schedule, now);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        Detach();
    }

    private async Task ApplyInstancesAsync(
        NexusCalendar calendar, IReadOnlyList<GoogleEvent> instances, string? zone, CancellationToken cancellationToken)
    {
        if (instances.Count == 0)
        {
            return;
        }

        var series = await RowsAsync(calendar, instances.Select(i => i.RecurringEventId!), cancellationToken);
        var seriesIds = series.Values.Select(s => s.Id).ToList();
        var replaced = await db.CalendarEvents
            .Where(e => e.OwnerId == calendar.OwnerId && e.RecurringEventId != null && seriesIds.Contains(e.RecurringEventId.Value))
            .ToListAsync(cancellationToken);
        var byId = replaced.ToDictionary(e => e.ExternalEventId!, StringComparer.Ordinal);
        var byStart = replaced.ToDictionary(e => (e.RecurringEventId!.Value, e.OriginalStartLocal!.Value));
        var now = time.GetStorableUtcNow();

        foreach (var source in instances.GroupBy(i => i.Id, StringComparer.Ordinal).Select(group => group.Last()))
        {
            // An occurrence of a series that was not sent, or was deleted, has nothing to hang from.
            if (!series.TryGetValue(source.RecurringEventId!, out var master) || master.RecurrenceRule is null
                || GoogleEventMirror.OriginalStart(source, master) is not { } original)
            {
                continue;
            }

            var cancelled = source.Status == GoogleEvent.Cancelled;
            var day = DateOnly.FromDateTime(original);
            if (!EventSchedule.IsInRange(day)
                || (cancelled ? master.Schedule.On(day) : GoogleEventMirror.Schedule(source, zone)) is not { } schedule)
            {
                continue;
            }

            byId.TryGetValue(source.Id, out var row);
            if (row is null && byStart.TryGetValue((master.Id, original), out var other))
            {
                // The provider now names this occurrence differently.
                db.CalendarEvents.Remove(other);
                await db.SaveChangesAsync(cancellationToken);
            }

            var added = row is null;
            row ??= CalendarEvent.CreateMirror(calendar.OwnerId, calendar.Id, source.Id, now);
            GoogleEventMirror.Apply(row, cancelled ? source with { Summary = master.Title, Recurrence = [] } : source with { Recurrence = [] }, schedule, now);
            row.BelongTo(master, original);
            if (cancelled)
            {
                row.Cancel(now);
            }

            if (added)
            {
                db.CalendarEvents.Add(row);
            }

            byId[source.Id] = row;
            byStart[(master.Id, original)] = row;
        }

        await db.SaveChangesAsync(cancellationToken);
        Detach();
    }

    private async Task<Dictionary<string, CalendarEvent>> RowsAsync(
        NexusCalendar calendar, IEnumerable<string> externalIds, CancellationToken cancellationToken)
    {
        var ids = externalIds.Distinct(StringComparer.Ordinal).ToList();
        return await db.CalendarEvents
            .Where(e => e.OwnerId == calendar.OwnerId && e.CalendarId == calendar.Id && ids.Contains(e.ExternalEventId!))
            .ToDictionaryAsync(e => e.ExternalEventId!, StringComparer.Ordinal, cancellationToken);
    }

    // So that reading a large calendar does not keep every row it has passed.
    private void Detach()
    {
        foreach (var entry in db.ChangeTracker.Entries<CalendarEvent>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private async Task<ExternalCalendarSyncState> StateAsync(Guid ownerId, Guid calendarId, CancellationToken cancellationToken)
    {
        var state = await db.ExternalCalendarSyncStates
            .SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.CalendarId == calendarId, cancellationToken);
        if (state is null)
        {
            state = ExternalCalendarSyncState.For(ownerId, calendarId);
            db.ExternalCalendarSyncStates.Add(state);
            await db.SaveChangesAsync(cancellationToken);
        }

        return state;
    }

    // One statement, so that of two runs only one takes the account. A run that crashed leaves a lease that runs out.
    private async Task<bool> ClaimAsync(Guid ownerId, Guid accountId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == accountId && a.Status == CalendarAccountStatus.Connected
                && (a.LeaseUntilUtc == null || a.LeaseUntilUtc < now))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.LeaseUntilUtc, now + Lease), cancellationToken) == 1;

    private async Task ExtendAsync(Guid ownerId, Guid accountId, CancellationToken cancellationToken)
    {
        var until = time.GetStorableUtcNow() + Lease;
        await db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.LeaseUntilUtc, until), cancellationToken);
    }

    private async Task FinishAsync(
        Guid ownerId,
        Guid accountId,
        DateTimeOffset started,
        SyncOutcome outcome,
        string? error,
        CancellationToken cancellationToken)
    {
        var now = time.GetStorableUtcNow();
        var next = now + (error == Code(GoogleFailure.RateLimited) ? LimitedInterval : Interval);
        await db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == accountId)
            .ExecuteUpdateAsync(
                set =>
                {
                    set.SetProperty(a => a.LeaseUntilUtc, (DateTimeOffset?)null)
                        // A request to sync that came during this run is kept.
                        .SetProperty(a => a.NextSyncUtc, a => a.NextSyncUtc > started ? a.NextSyncUtc : next)
                        .SetProperty(a => a.LastErrorCode, error)
                        .SetProperty(a => a.LastErrorUtc, error == null ? null : (DateTimeOffset?)now);
                    if (outcome == SyncOutcome.Completed)
                    {
                        set.SetProperty(a => a.LastSuccessfulSyncUtc, now);
                    }
                    else if (outcome == SyncOutcome.NeedsReconnection)
                    {
                        set.SetProperty(a => a.Status, CalendarAccountStatus.NeedsReconnection);
                    }
                },
                cancellationToken);

        if (outcome == SyncOutcome.NeedsReconnection)
        {
            db.CalendarSyncNotices.Add(CalendarSyncNotice.About(ownerId, SyncNoticeKind.ReconnectRequired, null, null, now));
            await db.SaveChangesAsync(cancellationToken);
        }

        var old = now - CompletedKeptFor;
        await db.CalendarSyncOperations
            .Where(o => o.OwnerId == ownerId && o.CompletedUtc < old
                && (o.State == SyncOperationState.Done || o.State == SyncOperationState.Cancelled))
            .ExecuteDeleteAsync(cancellationToken);
        var excess = await db.CalendarSyncNotices
            .Where(n => n.OwnerId == ownerId)
            .OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id)
            .Skip(CalendarSyncNotice.PerOwnerMax)
            .Select(n => n.Id)
            .ToListAsync(cancellationToken);
        if (excess.Count > 0)
        {
            await db.CalendarSyncNotices
                .Where(n => n.OwnerId == ownerId && excess.Contains(n.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }
    }

    private static string Code(GoogleFailure failure) => failure switch
    {
        GoogleFailure.RateLimited => "rate_limited",
        GoogleFailure.Unavailable => "google_unavailable",
        GoogleFailure.InvalidGrant => "invalid_grant",
        _ => "google_refused",
    };
}
