namespace Nexus.Application.Calendars.Google;

/// <summary>
/// Finds which account a notification is for. A notification comes from Google with no signed-in user, so this is
/// asked across users, and answers with identifiers only, and only for a channel and secret that match.
/// </summary>
public interface ICalendarChannelLookup
{
    Task<DueCalendarAccount?> FindAsync(string channelId, string token, CancellationToken cancellationToken);
}
