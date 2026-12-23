using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

public sealed class CalendarOutbox(NexusDbContext db, ICurrentUser currentUser, TimeProvider time) : ICalendarOutbox
{
    public async Task<IReadOnlyList<CalendarNotice>> ListNoticesAsync(CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return await db.CalendarSyncNotices.AsNoTracking()
            .Where(n => n.OwnerId == ownerId && n.DismissedUtc == null)
            .OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id)
            .Take(CalendarSyncNotice.PerOwnerMax)
            .Select(n => new CalendarNotice(n.Id, n.Kind, n.Subject, n.CreatedUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult> DismissNoticeAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var notice = await db.CalendarSyncNotices.SingleOrDefaultAsync(n => n.OwnerId == ownerId && n.Id == id, cancellationToken);
        if (notice is null)
        {
            return new ServiceResult.NotFound();
        }

        notice.Dismiss(time.GetStorableUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return new ServiceResult.Ok();
    }

    public Task<ServiceResult> RetryAsync(Guid eventId, CancellationToken cancellationToken) =>
        SettleAsync(
            eventId,
            (operation, now) => operation.Retry(now),
            readAgain: false,
            cancellationToken);

    // Giving up is left to the next read, which takes Google's copy whole, and removes what Google never had.
    public Task<ServiceResult> DiscardAsync(Guid eventId, CancellationToken cancellationToken) =>
        SettleAsync(
            eventId,
            (operation, now) => operation.Cancel(now),
            readAgain: true,
            cancellationToken);

    private async Task<ServiceResult> SettleAsync(
        Guid eventId,
        Action<CalendarSyncOperation, DateTimeOffset> settle,
        bool readAgain,
        CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var rows = await db.CalendarEvents
            .Where(e => e.OwnerId == ownerId && (e.Id == eventId || e.RecurringEventId == eventId))
            .ToListAsync(cancellationToken);
        var root = rows.SingleOrDefault(e => e.Id == eventId && e.RecurringEventId == null);
        if (root is null)
        {
            return new ServiceResult.NotFound();
        }

        var ids = rows.Select(e => (Guid?)e.Id).ToList();
        var operations = await db.CalendarSyncOperations
            .Where(o => o.OwnerId == ownerId && ids.Contains(o.EventId)
                && (o.State == SyncOperationState.Failed || (readAgain && o.State == SyncOperationState.Pending)))
            .ToListAsync(cancellationToken);
        if (operations.Count == 0)
        {
            return new ServiceResult.NotFound();
        }

        var now = time.GetStorableUtcNow();
        operations.ForEach(operation => settle(operation, now));
        if (readAgain)
        {
            (await db.ExternalCalendarSyncStates
                .SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.CalendarId == root.CalendarId, cancellationToken))
                ?.Restart();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult.Conflict();
        }

        var accountId = await db.Calendars.Where(c => c.OwnerId == ownerId && c.Id == root.CalendarId)
            .Select(c => c.AccountId)
            .SingleAsync(cancellationToken);
        await db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.NextSyncUtc, now), cancellationToken);
        return new ServiceResult.Ok();
    }
}
