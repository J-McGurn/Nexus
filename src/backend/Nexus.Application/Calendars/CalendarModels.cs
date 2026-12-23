using Nexus.Domain.Calendars;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Calendars;

public sealed record CalendarModel(
    Guid Id, CalendarKind Kind, string Name, string ColourKey, bool IsVisible, int SortOrder, string Version);

public sealed record UpdateCalendarCommand(bool? IsVisible, string? ColourKey, int? SortOrder, string? Version);

/// <summary>
/// When an event happens, as a request gives it: dates for an all-day event, and wall-clock times with their zone
/// for a timed one. The end of an all-day event is the day after its last day.
/// </summary>
public sealed record ScheduleInput(
    DateOnly? StartDate, DateOnly? EndDate, DateTime? StartLocal, DateTime? EndLocal, string? TimeZoneId);

public sealed record CreateEventCommand(
    Guid? CalendarId, string? Title, string? Description, string? Location, bool? AllDay, ScheduleInput Schedule);

/// <summary>Replaces every editable field. The calendar of an event never changes.</summary>
public sealed record UpdateEventCommand(
    string? Title, string? Description, string? Location, bool? AllDay, ScheduleInput Schedule, string? Version);

/// <summary>A move or resize. A timed event stays timed, and an all-day event stays all-day.</summary>
public sealed record RescheduleEventCommand(ScheduleInput Schedule, string? Version);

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
    IReadOnlySet<LocalTimeAdjustment> Adjustments);

public enum CalendarItemKind
{
    Event,
    Task,
    Project,
}

/// <summary>
/// One thing to show on the calendar: an event, a task's due date or a project's target date. Tasks and projects are
/// read from their own records. Nothing is copied.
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
}

/// <param name="Truncated">There were more items than one answer holds.</param>
public sealed record CalendarItems(IReadOnlyList<CalendarItem> Items, bool Truncated);
