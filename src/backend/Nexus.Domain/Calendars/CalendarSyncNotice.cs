using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

public enum SyncNoticeKind
{
    /// <summary>A change made in NEXUS was overtaken by a later one at the provider.</summary>
    EditReplacedByProvider,

    /// <summary>A change at the provider was overwritten by a later one made in NEXUS.</summary>
    ProviderChangeReplaced,

    /// <summary>A deletion and a change crossed, and the later one won.</summary>
    DeleteReplaced,
    CalendarUnavailable,
    ReconnectRequired,
    WriteFailed,
}

/// <summary>Something the sync did that the user should know about. Kept until dismissed, and only so many.</summary>
public sealed class CalendarSyncNotice : IOwnedByUser
{
    public const int PerOwnerMax = 100;

    private CalendarSyncNotice()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid? CalendarId { get; private set; }

    public SyncNoticeKind Kind { get; private set; }

    /// <summary>The title of the event it is about, as it was then, or the name of the calendar. Personal data.</summary>
    public string? Subject { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset? DismissedUtc { get; private set; }

    public static CalendarSyncNotice About(
        Guid ownerId, SyncNoticeKind kind, Guid? calendarId, string? subject, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            Kind = kind,
            CalendarId = calendarId,
            Subject = subject?.Length > CalendarEvent.TitleMaxLength ? subject[..CalendarEvent.TitleMaxLength] : subject,
            CreatedUtc = now,
        };

    public void Dismiss(DateTimeOffset now) => DismissedUtc ??= now;
}
