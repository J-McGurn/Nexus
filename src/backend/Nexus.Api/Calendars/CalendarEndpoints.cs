using System.Globalization;
using Nexus.Api.Common;
using Nexus.Api.Security;
using Nexus.Application.Calendars;
using Nexus.Application.Common;
using Nexus.Domain.Calendars;

namespace Nexus.Api.Calendars;

public static class CalendarEndpoints
{
    private const string Category = "Nexus.Api.Calendars";

    /// <summary>
    /// Maps <c>/calendars</c> and <c>/calendar</c>. Every endpoint needs authentication, and none takes a user
    /// identifier.
    /// </summary>
    public static RouteGroupBuilder MapCalendarEndpoints(this RouteGroupBuilder api)
    {
        var calendars = api.MapGroup("/calendars")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        calendars.MapGet("", ListCalendarsAsync)
            .WithName("ListCalendars")
            .WithSummary("The current user's calendars. The three NEXUS calendars are created on first use.")
            .Produces<CalendarListResponse>();

        calendars.MapPut("{id:guid}", UpdateCalendarAsync)
            .WithName("UpdateCalendar")
            .WithSummary("Changes how a calendar is shown: visibility, colour and position. Needs the current version.")
            .Produces<CalendarResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var calendar = api.MapGroup("/calendar")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        calendar.MapGet("items", ListItemsAsync)
            .WithName("ListCalendarItems")
            .WithSummary("Events, task due dates and project target dates between two instants, at most 93 days apart.")
            .Produces<CalendarItemsResponse>()
            .ProducesValidationProblem();

        calendar.MapPost("events", CreateEventAsync)
            .WithName("CreateCalendarEvent")
            .WithSummary("Creates an event.")
            .Produces<EventResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        calendar.MapGet("events/{id:guid}", GetEventAsync)
            .WithName("GetCalendarEvent")
            .WithSummary("One event, or with occurrenceStart one occurrence of a series.")
            .Produces<EventResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        calendar.MapPut("events/{id:guid}", UpdateEventAsync)
            .WithName("UpdateCalendarEvent")
            .WithSummary("Replaces an event's editable fields. Needs the current version, and for a series a scope.")
            .Produces<EventResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        calendar.MapPost("events/{id:guid}/reschedule", RescheduleEventAsync)
            .WithName("RescheduleCalendarEvent")
            .WithSummary("Moves or resizes an event. Needs the current version.")
            .Produces<EventResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        calendar.MapDelete("events/{id:guid}", DeleteEventAsync)
            .WithName("DeleteCalendarEvent")
            .WithSummary("Deletes an event, or part of a series. Needs the current version.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> ListCalendarsAsync(ICalendarService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(new CalendarListResponse(
            [.. (await service.ListCalendarsAsync(cancellationToken)).Select(CalendarResponse.From)]));

    private static async Task<IResult> UpdateCalendarAsync(
        Guid id, UpdateCalendarRequest request, ICalendarService service, CancellationToken cancellationToken) =>
        (await service.UpdateCalendarAsync(
            id,
            new UpdateCalendarCommand(request.IsVisible, request.ColourKey, request.SortOrder, request.Version),
            cancellationToken)).ToHttp(CalendarResponse.From);

    private static async Task<IResult> ListItemsAsync(
        string? from, string? to, ICalendarService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var start = Instant(errors, "from", from);
        var end = Instant(errors, "to", to);
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        return (await service.ListItemsAsync(start, end, cancellationToken)).ToHttp(CalendarItemsResponse.From);
    }

    private static async Task<IResult> CreateEventAsync(
        CreateEventRequest request,
        ICalendarService service,
        CalendarSyncSignal signal,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        Guid? calendarId = Guid.TryParse(request.CalendarId, out var parsed) ? parsed : null;
        var schedule = Schedule(
            errors, request.StartDate, request.EndDate, request.StartLocal, request.EndLocal, request.TimeZoneId);
        var recurrence = Recurrence(errors, request.Recurrence);
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateEventAsync(
            new CreateEventCommand(
                calendarId, request.Title, request.Description, request.Location, request.AllDay, schedule, recurrence),
            cancellationToken);
        Wake(signal, result);
        Log(loggerFactory, result, "created");
        return result is ServiceResult<EventModel>.Invalid invalid && invalid.Errors.ContainsKey("timeZoneId")
            ? CalendarProblems.InvalidTimeZone(invalid.Errors.ToDictionary())
            : result.ToCreated(EventResponse.From, created => $"{ApiRoutes.V1}/calendar/events/{created.Id}");
    }

    private static async Task<IResult> GetEventAsync(
        Guid id, string? occurrenceStart, ICalendarService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var occurrence = LocalTime(errors, "occurrenceStart", occurrenceStart);
        return errors.HasErrors
            ? TypedResults.ValidationProblem(errors.ToDictionary())
            : (await service.GetEventAsync(id, occurrence, cancellationToken)).ToHttp(EventResponse.From);
    }

    private static async Task<IResult> UpdateEventAsync(
        Guid id,
        string? scope,
        string? occurrenceStart,
        bool? preview,
        UpdateEventRequest request,
        ICalendarService service,
        CalendarSyncSignal signal,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var schedule = Schedule(
            errors, request.StartDate, request.EndDate, request.StartLocal, request.EndLocal, request.TimeZoneId);
        var recurrence = Recurrence(errors, request.Recurrence);
        var target = Target(errors, scope, occurrenceStart) with { Preview = preview ?? false };
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.UpdateEventAsync(
            id,
            new UpdateEventCommand(
                request.Title, request.Description, request.Location, request.AllDay, schedule, request.Version,
                recurrence, target),
            cancellationToken);
        Wake(signal, result);
        return Answer(result, target, loggerFactory, "updated");
    }

    private static async Task<IResult> RescheduleEventAsync(
        Guid id,
        string? scope,
        string? occurrenceStart,
        bool? preview,
        RescheduleEventRequest request,
        ICalendarService service,
        CalendarSyncSignal signal,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var schedule = Schedule(
            errors, request.StartDate, request.EndDate, request.StartLocal, request.EndLocal, request.TimeZoneId);
        var target = Target(errors, scope, occurrenceStart) with { Preview = preview ?? false };
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.RescheduleEventAsync(
            id, new RescheduleEventCommand(schedule, request.Version, target), cancellationToken);
        Wake(signal, result);
        return Answer(result, target, loggerFactory, "rescheduled");
    }

    private static async Task<IResult> DeleteEventAsync(
        Guid id,
        string? version,
        string? scope,
        string? occurrenceStart,
        ICalendarService service,
        CalendarSyncSignal signal,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var expected = TextRules.RequireVersion(errors, version);
        var target = Target(errors, scope, occurrenceStart);
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        // Deleting part of a series needs to say which part. An event that does not repeat names none.
        if (target.Scope is null)
        {
            var existing = await service.GetEventAsync(id, null, cancellationToken);
            if (existing is ServiceResult<EventModel>.Ok { Value.IsRecurring: true })
            {
                errors.Add("scope", CalendarRules.ScopeRequiredMessage);
                return TypedResults.ValidationProblem(errors.ToDictionary());
            }
        }
        else if (target.Scope != EditScope.Series && target.OccurrenceStart is null)
        {
            errors.Add("occurrenceStart", CalendarRules.OccurrenceRequiredMessage);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.DeleteEventAsync(id, expected, target, cancellationToken);
        if (result is ServiceResult.Ok)
        {
            // What was deleted may have been Google's.
            signal.Wake();
            loggerFactory.CreateLogger(Category).LogInformation("Event {EventId} deleted.", id);
        }

        return result.ToNoContent();
    }

    private static void Wake(CalendarSyncSignal signal, ServiceResult<EventModel> result)
    {
        if (result is ServiceResult<EventModel>.Ok { Value.Send: SendState.Pending })
        {
            signal.Wake();
        }
    }

    // A preview saved nothing, so it is not logged as a change.
    private static IResult Answer(
        ServiceResult<EventModel> result, EditTarget target, ILoggerFactory loggerFactory, string outcome)
    {
        if (!target.Preview)
        {
            Log(loggerFactory, result, outcome);
        }

        if (result is ServiceResult<EventModel>.Invalid invalid)
        {
            if (invalid.Errors.ContainsKey("timeZoneId"))
            {
                return CalendarProblems.InvalidTimeZone(invalid.Errors.ToDictionary());
            }

            if (invalid.Errors.TryGetValue("scope", out var messages)
                && messages.Contains(CalendarRules.NoLaterOccurrencesMessage))
            {
                return TypedResults.ValidationProblem(
                    invalid.Errors.ToDictionary(),
                    extensions: new Dictionary<string, object?> { ["code"] = "series_has_no_later_occurrences" });
            }
        }

        return target.Preview ? result.ToHttp(ChangePreviewResponse.From) : result.ToHttp(EventResponse.From);
    }

    private static EditTarget Target(ValidationErrors errors, string? scope, string? occurrenceStart)
    {
        EditScope? chosen = null;
        if (scope is not null)
        {
            if (EnumNames<EditScope>.TryParse(scope, out var parsed))
            {
                chosen = parsed;
            }
            else
            {
                errors.Add("scope", $"The scope must be one of: {EnumNames<EditScope>.List}.");
            }
        }

        return new EditTarget(chosen, LocalTime(errors, "occurrenceStart", occurrenceStart));
    }

    private static RecurrenceInput? Recurrence(ValidationErrors errors, RecurrenceRequest? request)
    {
        if (request is null)
        {
            return null;
        }

        var frequency = Name<RecurrenceFrequency>(errors, "recurrence.frequency", request.Frequency);
        var monthly = request.MonthlyMode is null
            ? null
            : (MonthlyMode?)Name<MonthlyMode>(errors, "recurrence.monthlyMode", request.MonthlyMode);
        var end = request.Ends is null ? RecurrenceEnd.Never : Name<RecurrenceEnd>(errors, "recurrence.ends", request.Ends);

        var weekdays = new List<DayOfWeek>();
        foreach (var name in request.Weekdays ?? [])
        {
            if (name is not null && WeekdayNames.TryParse(name, out var day))
            {
                weekdays.Add(day);
            }
            else
            {
                errors.Add("recurrence.weekdays", "The days must be two-letter names from mo to su.");
            }
        }

        return new RecurrenceInput(
            frequency, request.Interval, weekdays, monthly, end,
            QueryParsing.Date(errors, "recurrence.until", "end date", request.Until), request.Count);
    }

    private static T Name<T>(ValidationErrors errors, string field, string? value)
        where T : struct, Enum
    {
        if (value is not null && EnumNames<T>.TryParse(value, out var parsed))
        {
            return parsed;
        }

        errors.Add(field, $"The value must be one of: {EnumNames<T>.List}.");
        return default;
    }

    private static ScheduleInput Schedule(
        ValidationErrors errors,
        string? startDate,
        string? endDate,
        string? startLocal,
        string? endLocal,
        string? timeZoneId) =>
        new(
            QueryParsing.Date(errors, "startDate", "start date", startDate),
            QueryParsing.Date(errors, "endDate", "end date", endDate),
            LocalTime(errors, "startLocal", startLocal),
            LocalTime(errors, "endLocal", endLocal),
            timeZoneId);

    private static DateTime? LocalTime(ValidationErrors errors, string field, string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (DateTime.TryParseExact(
            value, EventResponse.LocalTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return local;
        }

        errors.Add(field, "Give a date and time written as YYYY-MM-DDTHH:mm.");
        return null;
    }

    // An instant must say its offset, so that it cannot be read in the server's zone by mistake.
    private static DateTimeOffset? Instant(ValidationErrors errors, string field, string? value)
    {
        if (value is null)
        {
            return null;
        }

        string[] formats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.fff'Z'"];
        if (DateTimeOffset.TryParseExact(
            value, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
        {
            return instant.ToUniversalTime();
        }

        errors.Add(field, "Give an instant written as YYYY-MM-DDTHH:mm:ssZ.");
        return null;
    }

    // The identifier and the outcome only. Titles, descriptions and locations are never logged.
    private static void Log(ILoggerFactory loggerFactory, ServiceResult<EventModel> result, string outcome)
    {
        if (result is ServiceResult<EventModel>.Ok ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Event {EventId} {Outcome}.", ok.Value.Id, outcome);
        }
    }
}
