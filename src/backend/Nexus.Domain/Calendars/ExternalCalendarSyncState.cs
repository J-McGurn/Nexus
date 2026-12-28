using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

public enum SyncStatus
{
    Ok,
    Retrying,
    Failed,

    /// <summary>The provider no longer lists the calendar.</summary>
    Unavailable,
}

/// <summary>Where the sync of one external calendar has got to.</summary>
public sealed class ExternalCalendarSyncState : IOwnedByUser
{
    private ExternalCalendarSyncState()
    {
    }

    public Guid CalendarId { get; private set; }

    public Guid OwnerId { get; private set; }

    /// <summary>What the provider gave at the end of the last read, to ask for what changed since. Null before one.</summary>
    public string? SyncToken { get; private set; }

    public DateTimeOffset? LastFullSyncUtc { get; private set; }

    public DateTimeOffset? LastSuccessfulSyncUtc { get; private set; }

    public SyncStatus Status { get; private set; }

    public string? LastErrorCode { get; private set; }

    public DateTimeOffset? LastErrorUtc { get; private set; }

    /// <summary>The channel that the provider notifies changes on, or null when there is none.</summary>
    public string? ChannelId { get; private set; }

    /// <summary>The provider's name for what is watched, needed to stop the channel.</summary>
    public string? ChannelResourceId { get; private set; }

    /// <summary>A hash of the secret the provider sends back with each notification.</summary>
    public byte[]? ChannelTokenHash { get; private set; }

    /// <summary>When the channel ends, or, without one, when to ask for one again.</summary>
    public DateTimeOffset? ChannelExpiresUtc { get; private set; }

    /// <summary>Whether to ask for a channel now: there is none, or it ends within <paramref name="margin"/>.</summary>
    public bool NeedsChannel(DateTimeOffset now, TimeSpan margin) =>
        ChannelExpiresUtc is not { } expires || expires <= (ChannelId is null ? now : now + margin);

    public void OpenChannel(string channelId, string resourceId, byte[] tokenHash, DateTimeOffset expires)
    {
        ChannelId = channelId;
        ChannelResourceId = resourceId;
        ChannelTokenHash = tokenHash;
        ChannelExpiresUtc = expires;
    }

    /// <summary>There is no channel any more.</summary>
    /// <param name="askAgainAt">Not before when, after the provider refused one.</param>
    public void CloseChannel(DateTimeOffset? askAgainAt = null)
    {
        ChannelId = null;
        ChannelResourceId = null;
        ChannelTokenHash = null;
        ChannelExpiresUtc = askAgainAt;
    }

    public static ExternalCalendarSyncState For(Guid ownerId, Guid calendarId) =>
        new() { OwnerId = ownerId, CalendarId = calendarId };

    public void Completed(string? syncToken, bool full, DateTimeOffset now)
    {
        SyncToken = syncToken;
        if (full)
        {
            LastFullSyncUtc = now;
        }

        LastSuccessfulSyncUtc = now;
        Status = SyncStatus.Ok;
        LastErrorCode = null;
        LastErrorUtc = null;
    }

    public void Failed(SyncStatus status, string code, DateTimeOffset now)
    {
        Status = status;
        LastErrorCode = code.Length > CalendarAccount.ErrorCodeMaxLength ? code[..CalendarAccount.ErrorCodeMaxLength] : code;
        LastErrorUtc = now;
    }

    /// <summary>Forgets where the last read got to, so that the next one reads everything.</summary>
    public void Restart()
    {
        SyncToken = null;
        LastFullSyncUtc = null;
    }
}
