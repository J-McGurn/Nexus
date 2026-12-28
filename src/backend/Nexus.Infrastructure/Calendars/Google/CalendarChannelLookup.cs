using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars.Google;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// The second, and last, query that reads past the ownership filter: a notification has no user. It matches both the
/// channel and the hash of its secret, and returns identifiers and nothing else. Nothing is written for the request:
/// what follows is done by the background sync, as the account's owner.
/// </summary>
public sealed class CalendarChannelLookup(NexusDbContext db) : ICalendarChannelLookup
{
    public async Task<DueCalendarAccount?> FindAsync(string channelId, string token, CancellationToken cancellationToken)
    {
        var hash = GoogleChannels.Hash(token);
        return await (
                from state in db.ExternalCalendarSyncStates.IgnoreQueryFilters()
                join calendar in db.Calendars on new { state.OwnerId, Id = state.CalendarId }
                    equals new { calendar.OwnerId, calendar.Id }
                where state.ChannelId == channelId && state.ChannelTokenHash == hash && calendar.AccountId != null
                select new DueCalendarAccount(calendar.AccountId!.Value, state.OwnerId))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
