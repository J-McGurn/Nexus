using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Google's notifications of change, from <c>Calendar:Push</c>. Off unless configured: it needs an address that
/// Google can reach over HTTPS. Without it, and beside it, calendars are read on a timer.
/// </summary>
public sealed class CalendarPushOptions
{
    public const string SectionName = "Calendar:Push";

    public bool Enabled { get; set; }

    /// <summary>The public address of the notification endpoint.</summary>
    public string? NotificationUrl { get; set; }

    public bool IsValid() =>
        !Enabled
        || (Uri.TryCreate(NotificationUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps);
}

/// <summary>
/// Keeps one channel open for each chosen calendar of an account, as that account's owner: opens it, replaces it
/// before it ends, and stops it when the calendar is no longer read. A failure here never fails a sync.
/// </summary>
internal sealed class GoogleChannels(
    NexusDbContext db,
    TimeProvider time,
    IGoogleCalendarClient google,
    CalendarPushOptions options,
    ILogger logger,
    Guid ownerId,
    string accessToken)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    public static readonly TimeSpan RenewalMargin = TimeSpan.FromDays(1);

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public async Task KeepAsync(Guid accountId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var calendars = await db.Calendars.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && c.AccountId == accountId)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var ids = calendars.Keys.ToList();
        var states = await db.ExternalCalendarSyncStates
            .Where(s => s.OwnerId == ownerId && ids.Contains(s.CalendarId))
            .ToListAsync(cancellationToken);

        foreach (var state in states)
        {
            var calendar = calendars[state.CalendarId];
            var now = time.GetStorableUtcNow();
            if (!calendar.IsSelected || state.Status == SyncStatus.Unavailable)
            {
                if (state.ChannelId is not null)
                {
                    await StopAsync(state.ChannelId, state.ChannelResourceId!, cancellationToken);
                    state.CloseChannel();
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            else if (options.Enabled && state.NeedsChannel(now, RenewalMargin))
            {
                await OpenAsync(calendar, state, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        db.ChangeTracker.Clear();
    }

    /// <summary>Stops one channel. It ends by itself if this does not reach Google.</summary>
    public async Task StopAsync(string channelId, string resourceId, CancellationToken cancellationToken)
    {
        try
        {
            await google.StopChannelAsync(accessToken, channelId, resourceId, cancellationToken);
        }
        catch (GoogleApiException exception)
        {
            logger.LogInformation("A notification channel was not stopped: {Failure}.", exception.Failure);
        }
    }

    // The new channel is opened before the old one is stopped, so that nothing falls between them.
    private async Task OpenAsync(
        NexusCalendar calendar, ExternalCalendarSyncState state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (oldId, oldResource, oldExpiry) = (state.ChannelId, state.ChannelResourceId, state.ChannelExpiresUtc);
        var channelId = GoogleOutbox.NewId();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        try
        {
            var channel = await google.WatchAsync(
                accessToken, calendar.ExternalCalendarId!, channelId, token, options.NotificationUrl!, Lifetime,
                cancellationToken);
            state.OpenChannel(channelId, channel.ResourceId, Hash(token), channel.ExpiresUtc);
        }
        catch (GoogleApiException exception)
        {
            logger.LogInformation("A notification channel was not opened: {Failure}.", exception.Failure);
            // Some calendars cannot be watched. Those are asked about once a day, others again on the next run.
            if (exception.Failure is GoogleFailure.Rejected or GoogleFailure.Forbidden or GoogleFailure.NotFound)
            {
                state.CloseChannel(now + RenewalMargin);
            }

            return;
        }

        if (oldId is not null)
        {
            if (oldExpiry <= now)
            {
                // Changes may have gone unannounced since it ended, so everything is read once more.
                state.Restart();
            }
            else
            {
                await StopAsync(oldId, oldResource!, cancellationToken);
            }
        }
    }
}
