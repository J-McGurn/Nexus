using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// The only query in the application that reads past the ownership filter: it runs with no user, to find which
/// accounts the background sync should run next. It returns identifiers and nothing else.
/// </summary>
public sealed class DueCalendarAccounts(NexusDbContext db, TimeProvider time) : IDueCalendarAccounts
{
    public async Task<IReadOnlyList<DueCalendarAccount>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var now = time.GetStorableUtcNow();
        return await db.CalendarAccounts
            .IgnoreQueryFilters()
            .Where(a => a.Status == CalendarAccountStatus.Connected
                && a.NextSyncUtc <= now
                && (a.LeaseUntilUtc == null || a.LeaseUntilUtc < now))
            .OrderBy(a => a.NextSyncUtc)
            .Take(limit)
            .Select(a => new DueCalendarAccount(a.Id, a.OwnerId))
            .ToListAsync(cancellationToken);
    }
}
