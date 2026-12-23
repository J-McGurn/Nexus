using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

/// <summary>
/// An event in a calendar. An all-day event holds dates, with an exclusive end, and no time zone. A timed event holds
/// its wall-clock start and end in its own IANA zone, and the same two moments in UTC, which range queries use.
/// <para>
/// A repeating event is one row that holds its rule. An occurrence that was changed or deleted on its own is a further
/// row that names the series and the occurrence it replaces, by the date and time the rule gave it. The others are not
/// stored: they are worked out when a range is read.
/// </para>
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

    public EventStatus Status { get; private set; }

    /// <summary>The <c>RRULE</c> of a series. Null for any other row.</summary>
    public string? RecurrenceRule { get; private set; }

    /// <summary>A moment after the last occurrence of a series that ends, for range reads to pass over it by.</summary>
    public DateTimeOffset? RecurrenceUntilUtc { get; private set; }

    /// <summary>The series whose occurrence this row replaces.</summary>
    public Guid? RecurringEventId { get; private set; }

    public DateTime? OriginalStartLocal { get; private set; }

    public string? OriginalStartTimeZoneId { get; private set; }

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

    /// <summary>Makes the event a series that follows <paramref name="rule"/>, or stops it repeating.</summary>
    public void Repeat(RecurrenceRule? rule, DateTimeOffset now)
    {
        if (RecurringEventId is not null)
        {
            throw new InvalidOperationException("One occurrence of a series cannot repeat.");
        }

        var schedule = Schedule;
        var text = rule?.ToText(
            schedule.FirstDay, schedule.IsAllDay ? null : TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId!));
        DateTimeOffset? after = null;
        if (rule?.Until is { } until)
        {
            // Past the end of the last occurrence in any zone.
            var length = schedule.IsAllDay
                ? schedule.EndDate!.Value.DayNumber - schedule.StartDate!.Value.DayNumber
                : (schedule.EndUtc!.Value - schedule.StartUtc!.Value).Days + 1;
            after = new DateTimeOffset(until.AddDays(length + 2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }

        if (text == RecurrenceRule && after == RecurrenceUntilUtc)
        {
            return;
        }

        RecurrenceRule = text;
        RecurrenceUntilUtc = after;
        UpdatedUtc = now;
    }

    /// <summary>
    /// The row that replaces one occurrence of a series. It holds its own text and times, which start as the series'.
    /// </summary>
    public static CalendarEvent ForOccurrence(
        CalendarEvent series, DateTime originalStart, EventSchedule schedule, DateTimeOffset now)
    {
        if (series.RecurrenceRule is null)
        {
            throw new ArgumentException("Only a series has occurrences.", nameof(series));
        }

        var row = Create(
            series.OwnerId, series.CalendarId, series.Title, series.Description, series.Location, schedule, now);
        row.RecurringEventId = series.Id;
        row.OriginalStartLocal = DateTime.SpecifyKind(originalStart, DateTimeKind.Unspecified);
        row.OriginalStartTimeZoneId = series.TimeZoneId;
        return row;
    }

    /// <summary>Deletes one occurrence of a series: the row stays to say that it is not there.</summary>
    public void Cancel(DateTimeOffset now)
    {
        if (RecurringEventId is null)
        {
            throw new InvalidOperationException("Only an occurrence of a series can be cancelled.");
        }

        Status = EventStatus.Cancelled;
        UpdatedUtc = now;
    }

    /// <summary>Hands a changed or deleted occurrence to the series that now holds its date, after a split.</summary>
    public void MoveToSeries(CalendarEvent series, DateTimeOffset now)
    {
        if (RecurringEventId is null || series.RecurrenceRule is null)
        {
            throw new InvalidOperationException("Only an occurrence can move, and only to a series.");
        }

        RecurringEventId = series.Id;
        UpdatedUtc = now;
    }

    /// <summary>Records that something in the series changed, so that its version does too.</summary>
    public void Touch(DateTimeOffset now) => UpdatedUtc = now;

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
