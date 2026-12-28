using System.Net;

namespace Nexus.Api.Tests.Support;

internal sealed record CalendarDto(
    Guid Id,
    string Kind,
    string Name,
    string ColourKey,
    bool IsVisible,
    int SortOrder,
    string Version,
    bool IsSelected,
    bool CanModify,
    string? AccessRole);

internal sealed record CalendarListDto(List<CalendarDto> Calendars);

internal sealed record EventDto(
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
    List<string> Warnings,
    bool IsRecurring,
    bool IsException,
    string? OccurrenceStart,
    RecurrenceDto? Recurrence,
    string? WebLink,
    int GuestCount,
    string Sync,
    string? SyncError);

internal sealed record ResetDto(string OccurrenceStart, string Title, bool Deleted);

internal sealed record PreviewDto(List<ResetDto> Reset);

internal sealed record RecurrenceDto(string Frequency, int Interval, List<string> Weekdays, string? MonthlyMode, DateOnly? Until);

internal sealed record ItemDto(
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
    string Sync);

internal sealed record ItemsDto(List<ItemDto> Items, bool Truncated);

/// <summary>Short forms of the calendar requests, each asserting that it succeeded.</summary>
internal static class CalendarRequests
{
    public const string CalendarsPath = "/api/v1/calendars";
    public const string EventsPath = "/api/v1/calendar/events";
    public const string ItemsPath = "/api/v1/calendar/items";

    public static async Task<List<CalendarDto>> CalendarsAsync(this TestClient client) =>
        (await (await client.GetAsync(CalendarsPath)).ReadAsync<CalendarListDto>()).Calendars;

    public static async Task<Guid> PersonalCalendarAsync(this TestClient client) =>
        (await client.CalendarsAsync()).Single(c => c.Kind == "personal").Id;

    public static async Task<EventDto> CreateTimedEventAsync(
        this TestClient client, Guid calendarId, string title, string startLocal, string endLocal, string timeZoneId = "Europe/London") =>
        await (await client.PostAsync(EventsPath, new { calendarId, title, startLocal, endLocal, timeZoneId }))
            .ReadAsync<EventDto>(HttpStatusCode.Created);

    public static async Task<EventDto> CreateAllDayEventAsync(
        this TestClient client, Guid calendarId, string title, string startDate, string endDate) =>
        await (await client.PostAsync(EventsPath, new { calendarId, title, allDay = true, startDate, endDate }))
            .ReadAsync<EventDto>(HttpStatusCode.Created);

    public static async Task<ItemsDto> ItemsAsync(this TestClient client, string from, string to) =>
        await (await client.GetAsync($"{ItemsPath}?from={from}&to={to}")).ReadAsync<ItemsDto>();
}
