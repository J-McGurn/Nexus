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
