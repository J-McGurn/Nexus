using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

/// <summary>
/// An event in a calendar. An all-day event holds dates, with an exclusive end, and no time zone. A timed event holds
/// its wall-clock start and end in its own IANA zone, and the same two moments in UTC, which range queries use.
/// </summary>
public sealed class CalendarEvent : IOwnedByUser
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const int LocationMaxLength = 300;

    private CalendarEvent()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid CalendarId { get; private set; }

    public EventOrigin Origin { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string? Location { get; private set; }

    public bool IsAllDay { get; private set; }

    public DateOnly? StartDate { get; private set; }

    /// <summary>The day after the last day of an all-day event.</summary>
    public DateOnly? EndDate { get; private set; }

    public DateTime? StartLocal { get; private set; }

    public DateTime? EndLocal { get; private set; }

    public string? TimeZoneId { get; private set; }

    public DateTimeOffset? StartUtc { get; private set; }

    public DateTimeOffset? EndUtc { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }
}
