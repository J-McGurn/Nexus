using System.Globalization;
using Nexus.Api.Common;
using Nexus.Application.Calendars;
using Nexus.Domain.Calendars;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Calendars;

// Requests carry no owner or user. Dates and times are text, so that a bad one is reported on its own field.

public sealed record UpdateCalendarRequest(bool? IsVisible, string? ColourKey, int? SortOrder, string? Version);

public sealed record CreateEventRequest(
    string? CalendarId,
    string? Title,
    string? Description,
    string? Location,
    bool? AllDay,
    string? StartDate,
    string? EndDate,
    string? StartLocal,
    string? EndLocal,
    string? TimeZoneId);

public sealed record UpdateEventRequest(
    string? Title,
    string? Description,
    string? Location,
    bool? AllDay,
    string? StartDate,
    string? EndDate,
    string? StartLocal,
    string? EndLocal,
    string? TimeZoneId,
    string? Version);

public sealed record RescheduleEventRequest(
    string? StartDate, string? EndDate, string? StartLocal, string? EndLocal, string? TimeZoneId, string? Version);

public sealed record CalendarResponse(
    Guid Id, string Kind, string Name, string ColourKey, bool IsVisible, int SortOrder, string Version)
{
    public static CalendarResponse From(CalendarModel model) =>
        new(model.Id, EnumNames<CalendarKind>.Name(model.Kind), model.Name, model.ColourKey, model.IsVisible, model.SortOrder, model.Version);
}

public sealed record CalendarListResponse(IReadOnlyList<CalendarResponse> Calendars);

/// <param name="Warnings">
/// <c>nonexistent_local_time</c> when a time did not exist on a day the clocks go forward and was moved on.
/// </param>
public sealed record EventResponse(
    Guid Id,
    Guid CalendarId,
    string Title,
    string? Description,
    string? Location,
    bool AllDay,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? StartLocal,
    string? EndLocal,
    string? TimeZoneId,
    DateTimeOffset? StartUtc,
    DateTimeOffset? EndUtc,
    string Origin,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version,
    IReadOnlyList<string> Warnings)
{
    public const string NonexistentLocalTimeWarning = "nonexistent_local_time";

    public const string LocalTimeFormat = "yyyy-MM-dd'T'HH:mm";

    public static EventResponse From(EventModel model) =>
        new(
            model.Id,
            model.CalendarId,
            model.Title,
            model.Description,
            model.Location,
            model.Schedule.IsAllDay,
            model.Schedule.StartDate,
            model.Schedule.EndDate,
            model.Schedule.StartLocal?.ToString(LocalTimeFormat, CultureInfo.InvariantCulture),
            model.Schedule.EndLocal?.ToString(LocalTimeFormat, CultureInfo.InvariantCulture),
            model.Schedule.TimeZoneId,
            model.Schedule.StartUtc,
            model.Schedule.EndUtc,
            EnumNames<EventOrigin>.Name(model.Origin),
            model.CreatedUtc,
            model.UpdatedUtc,
            model.Version,
            model.Adjustments.Contains(LocalTimeAdjustment.Skipped) ? [NonexistentLocalTimeWarning] : []);
}

/// <summary>One thing on the calendar. <c>id</c> is the identifier of the event, task or project that <c>kind</c> names.</summary>
public sealed record CalendarItemResponse(
    string Kind,
    Guid Id,
    Guid CalendarId,
    string Title,
    bool AllDay,
    DateOnly? StartDate,
    DateOnly? EndDate,
    DateTimeOffset? StartUtc,
    DateTimeOffset? EndUtc,
    string? TimeZoneId,
    string Version,
    string? Key,
    string? Status,
    bool Completed,
    bool Overdue,
    bool Archived)
{
    public static CalendarItemResponse From(CalendarItem item) =>
        new(
            EnumNames<CalendarItemKind>.Name(item.Kind),
            item.Id,
            item.CalendarId,
            item.Title,
            item.AllDay,
            item.StartDate,
            item.EndDate,
            item.StartUtc,
            item.EndUtc,
            item.TimeZoneId,
            item.Version,
            item.Key,
            item.TaskStatus is { } status ? EnumNames<TaskItemStatus>.Name(status) : null,
            item.Completed,
            item.Overdue,
            item.Archived);
}

public sealed record CalendarItemsResponse(IReadOnlyList<CalendarItemResponse> Items, bool Truncated)
{
    public static CalendarItemsResponse From(CalendarItems items) =>
        new([.. items.Items.Select(CalendarItemResponse.From)], items.Truncated);
}
