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

    public EventSchedule Schedule =>
        EventSchedule.Stored(IsAllDay, StartDate, EndDate, StartLocal, EndLocal, TimeZoneId, StartUtc, EndUtc);

    /// <summary>A new event of the user's own, made in NEXUS.</summary>
    public static CalendarEvent Create(
        Guid ownerId,
        Guid calendarId,
        string title,
        string? description,
        string? location,
        EventSchedule schedule,
        DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("An event needs an owner.", nameof(ownerId));
        }

        if (calendarId == Guid.Empty)
        {
            throw new ArgumentException("An event needs a calendar.", nameof(calendarId));
        }

        Guard(title, description, location);
        var created = new CalendarEvent
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            CalendarId = calendarId,
            Origin = EventOrigin.Nexus,
            Title = title,
            Description = description,
            Location = location,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
        created.Set(schedule);
        return created;
    }

    /// <summary>Replaces the editable fields. The calendar of an event never changes. Returns whether anything did.</summary>
    public bool Update(string title, string? description, string? location, EventSchedule schedule, DateTimeOffset now)
    {
        Guard(title, description, location);
        if (title == Title && description == Description && location == Location && schedule == Schedule)
        {
            return false;
        }

        Title = title;
        Description = description;
        Location = location;
        Set(schedule);
        UpdatedUtc = now;
        return true;
    }

    /// <summary>Moves or resizes the event. Returns whether anything changed.</summary>
    public bool Reschedule(EventSchedule schedule, DateTimeOffset now) => Update(Title, Description, Location, schedule, now);

    private static void Guard(string title, string? description, string? location)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > TitleMaxLength)
        {
            throw new ArgumentException($"A title has 1 to {TitleMaxLength} characters.", nameof(title));
        }

        if (description?.Length > DescriptionMaxLength)
        {
            throw new ArgumentException($"A description has at most {DescriptionMaxLength} characters.", nameof(description));
        }

        if (location?.Length > LocationMaxLength)
        {
            throw new ArgumentException($"A location has at most {LocationMaxLength} characters.", nameof(location));
        }
    }

    private void Set(EventSchedule schedule)
    {
        IsAllDay = schedule.IsAllDay;
        StartDate = schedule.StartDate;
        EndDate = schedule.EndDate;
        StartLocal = schedule.StartLocal;
        EndLocal = schedule.EndLocal;
        TimeZoneId = schedule.TimeZoneId;
        StartUtc = schedule.StartUtc;
        EndUtc = schedule.EndUtc;
    }
}
