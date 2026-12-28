using System.Globalization;
using Nexus.Api.Common;
using Nexus.Application.Calendars;
using Nexus.Domain.Calendars;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Calendars;

// Requests carry no owner or user. Dates and times are text, so that a bad one is reported on its own field.

public sealed record UpdateCalendarRequest(bool? IsVisible, string? ColourKey, int? SortOrder, string? Version);

/// <summary>
/// A repeat rule. <c>frequency</c> is daily, weekly, monthly or yearly; <c>weekdays</c> are two-letter names from mo
/// to su; <c>monthlyMode</c> is dayOfMonth, nthWeekday or lastWeekday; <c>ends</c> is never, onDate or after.
/// </summary>
public sealed record RecurrenceRequest(
    string? Frequency,
    int? Interval,
    IReadOnlyList<string>? Weekdays,
    string? MonthlyMode,
    string? Ends,
    string? Until,
    int? Count);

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
    string? TimeZoneId,
    RecurrenceRequest? Recurrence = null);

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
    string? Version,
    RecurrenceRequest? Recurrence = null);

public sealed record RescheduleEventRequest(
    string? StartDate, string? EndDate, string? StartLocal, string? EndLocal, string? TimeZoneId, string? Version);

public sealed record CalendarResponse(
    Guid Id,
    string Kind,
    string Name,
    string ColourKey,
    bool IsVisible,
    int SortOrder,
    string Version,
    bool IsSelected,
    bool CanModify,
    string? AccessRole)
{
    public static CalendarResponse From(CalendarModel model) =>
        new(model.Id, EnumNames<CalendarKind>.Name(model.Kind), model.Name, model.ColourKey, model.IsVisible,
            model.SortOrder, model.Version, model.IsSelected, model.CanModify, model.AccessRole);
}

public sealed record CalendarListResponse(IReadOnlyList<CalendarResponse> Calendars);

/// <summary>The rule of a series. A number of occurrences has been turned into the date it ends on.</summary>
public sealed record RecurrenceResponse(
    string Frequency, int Interval, IReadOnlyList<string> Weekdays, string? MonthlyMode, DateOnly? Until)
{
    public static RecurrenceResponse From(RecurrenceRule rule) =>
        new(
            EnumNames<RecurrenceFrequency>.Name(rule.Frequency),
            rule.Interval,
            [.. rule.Weekdays.Select(WeekdayNames.Of)],
            rule.Monthly is { } monthly ? EnumNames<MonthlyMode>.Name(monthly) : null,
            rule.Until);
}

internal static class WeekdayNames
{
    // In the order of DayOfWeek, which starts on Sunday.
    private static readonly string[] Names = ["su", "mo", "tu", "we", "th", "fr", "sa"];

    public static string Of(DayOfWeek day) => Names[(int)day];

    public static bool TryParse(string name, out DayOfWeek day)
    {
        var index = Array.IndexOf(Names, name);
        day = (DayOfWeek)Math.Max(index, 0);
        return index >= 0;
    }
}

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
    IReadOnlyList<string> Warnings,
    bool IsRecurring,
    bool IsException,
    string? OccurrenceStart,
    RecurrenceResponse? Recurrence,
    string? WebLink,
    int GuestCount,
    string Sync,
    string? SyncError)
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
            model.Adjustments.Contains(LocalTimeAdjustment.Skipped) ? [NonexistentLocalTimeWarning] : [],
            model.IsRecurring || model.Rule is not null,
            model.IsException,
            model.OccurrenceStart?.ToString(LocalTimeFormat, CultureInfo.InvariantCulture),
            model.Rule is { } rule ? RecurrenceResponse.From(rule) : null,
            model.WebLink,
            model.GuestCount,
            EnumNames<SendState>.Name(model.Send),
            model.SendError);
}

public sealed record ResetOccurrenceResponse(string OccurrenceStart, string Title, bool Deleted);

/// <summary>
/// What a change to a series would reset, asked for with <c>preview=true</c>. Nothing was saved.
/// </summary>
public sealed record ChangePreviewResponse(IReadOnlyList<ResetOccurrenceResponse> Reset)
{
    public static ChangePreviewResponse From(EventModel model) =>
        new([.. model.Reset.Select(occurrence => new ResetOccurrenceResponse(
            occurrence.OccurrenceStart.ToString(EventResponse.LocalTimeFormat, CultureInfo.InvariantCulture),
            occurrence.Title,
            occurrence.Deleted))]);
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
    bool Archived,
    bool IsRecurring,
    bool IsException,
    string? OccurrenceStart,
    string Origin,
    bool Editable,
    string Sync)
{
    /// <summary>The status of a mirrored series whose rule cannot be expanded.</summary>
    public const string NotExpandableStatus = "series_not_expandable";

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
            item.NotExpandable ? NotExpandableStatus
                : item.TaskStatus is { } status ? EnumNames<TaskItemStatus>.Name(status) : null,
            item.Completed,
            item.Overdue,
            item.Archived,
            item.IsRecurring,
            item.IsException,
            item.OccurrenceStart?.ToString(EventResponse.LocalTimeFormat, CultureInfo.InvariantCulture),
            EnumNames<EventOrigin>.Name(item.Origin),
            item.Editable,
            EnumNames<SendState>.Name(item.Send));
}

public sealed record CalendarItemsResponse(IReadOnlyList<CalendarItemResponse> Items, bool Truncated)
{
    public static CalendarItemsResponse From(CalendarItems items) =>
        new([.. items.Items.Select(CalendarItemResponse.From)], items.Truncated);
}
