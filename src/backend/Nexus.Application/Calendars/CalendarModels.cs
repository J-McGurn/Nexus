using Nexus.Domain.Calendars;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Calendars;

public sealed record CalendarModel(
    Guid Id, CalendarKind Kind, string Name, string ColourKey, bool IsVisible, int SortOrder, string Version)
{
    public bool IsSelected { get; init; } = true;

    /// <summary>Whether the calendar's provider would let its events be changed.</summary>
    public bool CanModify { get; init; }

    public string? AccessRole { get; init; }
}

public sealed record UpdateCalendarCommand(bool? IsVisible, string? ColourKey, int? SortOrder, string? Version);

/// <summary>
/// When an event happens, as a request gives it: dates for an all-day event, and wall-clock times with their zone
/// for a timed one. The end of an all-day event is the day after its last day.
/// </summary>
public sealed record ScheduleInput(
    DateOnly? StartDate, DateOnly? EndDate, DateTime? StartLocal, DateTime? EndLocal, string? TimeZoneId);

/// <summary>Which occurrences of a series a change applies to.</summary>
public enum EditScope
{
    /// <summary>The one occurrence only.</summary>
    Occurrence,

    /// <summary>The occurrence and every later one, which become a series of their own.</summary>
    Following,

    /// <summary>The whole series.</summary>
    Series,
}

/// <summary>
/// What a change to a series is about. <paramref name="OccurrenceStart"/> is the occurrence's key: the date and time
/// that the rule gave it, in the series' zone. A change to an event that does not repeat names neither.
/// </summary>
public sealed record EditTarget(EditScope? Scope = null, DateTime? OccurrenceStart = null)
{
    /// <summary>Works out what the change would do, and saves nothing.</summary>
    public bool Preview { get; init; }
}

/// <summary>
/// An occurrence that was changed or deleted on its own, and that a change to its series would reset: its own changes
/// would be lost, or, when it was deleted, it would be back.
/// </summary>
public sealed record ResetOccurrence(DateTime OccurrenceStart, string Title, bool Deleted);

public enum RecurrenceEnd
{
    Never,
    OnDate,
    After,
}

/// <summary>A repeat rule as a request gives it. The days that a monthly rule uses come from the start date.</summary>
public sealed record RecurrenceInput(
    RecurrenceFrequency Frequency,
    int? Interval,
    IReadOnlyList<DayOfWeek> Weekdays,
    MonthlyMode? Monthly,
    RecurrenceEnd End,
    DateOnly? Until,
    int? Count);

public sealed record CreateEventCommand(
    Guid? CalendarId,
    string? Title,
    string? Description,
    string? Location,
    bool? AllDay,
    ScheduleInput Schedule,
    RecurrenceInput? Recurrence = null);

/// <summary>
/// Replaces every editable field. The calendar of an event never changes. For a series, the fields are those of the
/// occurrence that was opened, and no rule means that it does not repeat, except for a change of one occurrence.
/// </summary>
public sealed record UpdateEventCommand(
    string? Title,
    string? Description,
    string? Location,
    bool? AllDay,
    ScheduleInput Schedule,
    string? Version,
    RecurrenceInput? Recurrence = null,
    EditTarget? Target = null);

/// <summary>A move or resize. A timed event stays timed, and an all-day event stays all-day.</summary>
public sealed record RescheduleEventCommand(ScheduleInput Schedule, string? Version, EditTarget? Target = null);

public sealed record EventModel(
    Guid Id,
    Guid CalendarId,
    string Title,
    string? Description,
    string? Location,
    EventSchedule Schedule,
    EventOrigin Origin,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version,
    IReadOnlySet<LocalTimeAdjustment> Adjustments)
{
    /// <summary>The rule of the series the event belongs to. Null when it does not repeat.</summary>
    public RecurrenceRule? Rule { get; init; }

    /// <summary>The key of the occurrence that is described.</summary>
    public DateTime? OccurrenceStart { get; init; }

    /// <summary>Whether the occurrence was changed on its own.</summary>
    public bool IsException { get; init; }

    /// <summary>The provider's page for a mirrored event.</summary>
    public string? WebLink { get; init; }

    /// <summary>How many guests the provider says a mirrored event has.</summary>
    public int GuestCount { get; init; }

    /// <summary>Whether a change to it has still to reach the provider.</summary>
    public SendState Send { get; init; }

    /// <summary>Why the provider refused a change.</summary>
    public string? SendError { get; init; }

    /// <summary>The event repeats. A mirrored series may follow a rule that <see cref="Rule"/> cannot describe.</summary>
    public bool IsRecurring { get; init; }

    /// <summary>The occurrences that a change to a series reset, in order.</summary>
    public IReadOnlyList<ResetOccurrence> Reset { get; init; } = [];
}

/// <summary>Where a change to a provider's event has got to.</summary>
public enum SendState
{
    /// <summary>The provider holds what NEXUS shows.</summary>
    Sent,
    Pending,

    /// <summary>The provider refused it.</summary>
    Failed,
}

public enum CalendarItemKind
{
    Event,
    Task,
    Project,
}

/// <summary>
/// One thing to show on the calendar: an event or one occurrence of a series, a task's due date or a project's target
/// date. The identifier of an occurrence is its series'. Tasks and projects are read from their own records.
/// </summary>
public sealed record CalendarItem(
    CalendarItemKind Kind,
    Guid Id,
    Guid CalendarId,
    string Title,
    bool AllDay,
    DateOnly? StartDate,
    DateOnly? EndDate,
    DateTimeOffset? StartUtc,
    DateTimeOffset? EndUtc,
    string? TimeZoneId,
    string Version)
{
    /// <summary>A task's key.</summary>
    public string? Key { get; init; }

    public TaskItemStatus? TaskStatus { get; init; }

    /// <summary>A task that is done.</summary>
    public bool Completed { get; init; }

    /// <summary>An open task due before today in the user's zone.</summary>
    public bool Overdue { get; init; }

    /// <summary>A project that is archived.</summary>
    public bool Archived { get; init; }

    public bool IsRecurring { get; init; }

    public EventOrigin Origin { get; init; }

    /// <summary>Whether a change to it has still to reach the provider.</summary>
    public SendState Send { get; init; }

    /// <summary>Whether NEXUS can change the entry.</summary>
    public bool Editable { get; init; } = true;

    /// <summary>A mirrored series whose rule cannot be expanded: its first occurrence alone is shown.</summary>
    public bool NotExpandable { get; init; }

    /// <summary>An occurrence that was changed on its own.</summary>
    public bool IsException { get; init; }

    /// <summary>The key of the occurrence, which a change names it by.</summary>
    public DateTime? OccurrenceStart { get; init; }
}

/// <param name="Truncated">There were more items than one answer holds.</param>
public sealed record CalendarItems(IReadOnlyList<CalendarItem> Items, bool Truncated);
