using Nexus.Api.Common;
using Nexus.Api.RateLimiting;
using Nexus.Api.Security;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Common;

namespace Nexus.Api.Calendars;

/// <summary>Finishes a connection with what Google sent back to the browser.</summary>
public sealed record CompleteGoogleAuthorisationRequest(string? Code, string? State);

public sealed record GoogleStatusResponse(
    bool Configured, string State, string? AccountLabel, DateTimeOffset? LastSyncUtc, string? LastError)
{
    public static GoogleStatusResponse From(GoogleConnectionStatus status) =>
        new(status.Configured, EnumNames<GoogleConnectionState>.Name(status.State), status.AccountLabel,
            status.LastSyncUtc, status.LastErrorCode);
}

public sealed record GoogleAuthorisationResponse(string AuthorisationUrl);

public sealed record DisconnectGoogleRequest(bool? Confirm);

public sealed record SelectGoogleCalendarRequest(bool? IsSelected, string? Version);

public sealed record GoogleCalendarResponse(
    Guid CalendarId,
    string Name,
    string AccessRole,
    bool IsSelected,
    bool IsAvailable,
    string? SyncError,
    DateTimeOffset? LastSyncUtc,
    string Version)
{
    public static GoogleCalendarResponse From(GoogleCalendarModel model) =>
        new(model.CalendarId, model.Name, model.AccessRole, model.IsSelected, model.IsAvailable, model.SyncError,
            model.LastSyncUtc, model.Version);
}

public sealed record GoogleCalendarListResponse(IReadOnlyList<GoogleCalendarResponse> Calendars);

public static class GoogleEndpoints
{
    public const string CookieName = "Nexus.CalendarAuth";
    public const string ScopeMissingCode = "google_scope_missing";
    public const string FailedCode = "google_authorisation_failed";

    private const string Category = "Nexus.Api.Calendars";
    private const string SettingsPage = "/calendar/settings";

    public static RouteGroupBuilder MapGoogleEndpoints(this RouteGroupBuilder api)
    {
        var google = api.MapGroup("/calendar/google")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        google.MapGet("", StatusAsync)
            .WithName("GetGoogleConnection")
            .WithSummary("Whether a Google account is connected, and how its sync is doing.")
            .Produces<GoogleStatusResponse>();

        google.MapPost("authorisations", StartAsync)
            .RequireRateLimiting(RateLimitingExtensions.CalendarAuthorisationPolicy)
            .WithName("StartGoogleAuthorisation")
            .WithSummary("Starts a connection. Returns Google's address and sets a short-lived cookie.")
            .Produces<GoogleAuthorisationResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        google.MapGet("callback", Callback)
            .AllowAnonymous()
            .WithName("GoogleAuthorisationCallback")
            .WithSummary("Where Google sends the browser back. It saves nothing and redirects to calendar settings.");

        google.MapPost("authorisations/complete", CompleteAsync)
            .WithName("CompleteGoogleAuthorisation")
            .WithSummary("Finishes the connection that this user started in this browser.")
            .Produces<GoogleStatusResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        google.MapPost("sync", SyncNowAsync)
            .AddEndpointFilter<CalendarSyncRateLimitFilter>()
            .WithName("SyncGoogleNow")
            .WithSummary("Asks for the connected account to be read now. Answers before the read has happened.")
            .Produces<GoogleStatusResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        google.MapPost("disconnect", DisconnectAsync)
            .WithName("DisconnectGoogle")
            .WithSummary("Withdraws the grant and removes what was mirrored. Nothing at Google changes.")
            .Produces<GoogleStatusResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        google.MapGet("calendars", ListCalendarsAsync)
            .WithName("ListGoogleCalendars")
            .WithSummary("The calendars of the connected account, with which are chosen.")
            .Produces<GoogleCalendarListResponse>();

        google.MapPut("calendars/{calendarId:guid}", SelectCalendarAsync)
            .WithName("SelectGoogleCalendar")
            .WithSummary("Chooses a calendar to show and synchronise, or stops. Needs its current version.")
            .Produces<GoogleCalendarResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> SyncNowAsync(
        IGoogleConnectionService service, CalendarSyncSignal signal, CancellationToken cancellationToken)
    {
        var result = await service.RequestSyncAsync(cancellationToken);
        if (result is ServiceResult<GoogleConnectionStatus>.Ok ok)
        {
            signal.Wake();
            return TypedResults.Accepted((string?)null, GoogleStatusResponse.From(ok.Value));
        }

        return result.ToHttp(GoogleStatusResponse.From);
    }

    private static async Task<IResult> DisconnectAsync(
        DisconnectGoogleRequest request,
        IGoogleConnectionService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var result = await service.DisconnectAsync(request.Confirm, cancellationToken);
        if (result is ServiceResult<GoogleConnectionStatus>.Ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("A Google account was disconnected.");
        }

        return result.ToHttp(GoogleStatusResponse.From);
    }

    private static async Task<IResult> ListCalendarsAsync(IGoogleCalendarSelection selection, CancellationToken cancellationToken) =>
        TypedResults.Ok(new GoogleCalendarListResponse(
            [.. (await selection.ListAsync(cancellationToken)).Select(GoogleCalendarResponse.From)]));

    private static async Task<IResult> SelectCalendarAsync(
        Guid calendarId,
        SelectGoogleCalendarRequest request,
        IGoogleCalendarSelection selection,
        CalendarSyncSignal signal,
        CancellationToken cancellationToken)
    {
        var result = await selection.SelectAsync(calendarId, request.IsSelected, request.Version, cancellationToken);
        if (result is ServiceResult<GoogleCalendarModel>.Ok { Value.IsSelected: true })
        {
            signal.Wake();
        }

        return result.ToHttp(GoogleCalendarResponse.From);
    }

    private static async Task<IResult> StatusAsync(IGoogleConnectionService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(GoogleStatusResponse.From(await service.GetStatusAsync(cancellationToken)));

    private static async Task<IResult> StartAsync(
        HttpContext context, IGoogleConnectionService service, IHostEnvironment environment, CancellationToken cancellationToken)
    {
        var result = await service.StartAsync(cancellationToken);
        if (result is ServiceResult<GoogleAuthorisationStart>.Ok ok)
        {
            // Lax, not Strict: the specified cookie of this flow. It holds the state value and nothing else.
            context.Response.Cookies.Append(CookieName, ok.Value.State, Cookie(context, environment, CalendarAuthorisationLifetime));
        }

        return result.ToHttp(start => new GoogleAuthorisationResponse(start.Url.AbsoluteUri));
    }

    // Anonymous, because the session cookie is SameSite=Strict and is not sent on Google's redirect. It reads and
    // writes nothing: it only carries what Google sent to the settings page, which finishes as a signed-in request.
    // The values travel in the fragment, which the browser does not send to any server.
    private static IResult Callback(HttpContext context, string? code, string? state, string? error)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";

        var outcome = error is not null
            ? "google=denied"
            : code is { Length: > 0 and <= 2048 } && state is { Length: > 0 and <= 128 }
                ? $"google=callback&code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}"
                : "google=failed";
        return TypedResults.Redirect($"{SettingsPage}#{outcome}");
    }

    private static async Task<IResult> CompleteAsync(
        CompleteGoogleAuthorisationRequest request,
        HttpContext context,
        IGoogleConnectionService service,
        IHostEnvironment environment,
        ILoggerFactory loggerFactory,
        CalendarSyncSignal signal,
        CancellationToken cancellationToken)
    {
        var browserState = context.Request.Cookies[CookieName];
        var result = await service.CompleteAsync(request.Code, request.State, browserState, cancellationToken);
        context.Response.Cookies.Delete(CookieName, Cookie(context, environment, null));

        if (result is ServiceResult<GoogleConnectionStatus>.Invalid invalid)
        {
            var missing = invalid.Errors.Values.Any(m => m.Contains(IGoogleConnectionService.ScopeMissingMessage));
            return TypedResults.ValidationProblem(
                invalid.Errors.ToDictionary(),
                extensions: new Dictionary<string, object?> { ["code"] = missing ? ScopeMissingCode : FailedCode });
        }

        if (result is ServiceResult<GoogleConnectionStatus>.Ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("A Google account was connected.");
            signal.Wake();
        }

        return result.ToHttp(GoogleStatusResponse.From);
    }

    private static readonly TimeSpan CalendarAuthorisationLifetime = TimeSpan.FromMinutes(10);

    private static CookieOptions Cookie(HttpContext context, IHostEnvironment environment, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        // Secure everywhere except Development, where the API is served over plain HTTP on localhost.
        Secure = context.Request.IsHttps || !environment.IsDevelopment(),
        SameSite = SameSiteMode.Lax,
        Path = $"{ApiRoutes.V1}/calendar/google",
        MaxAge = lifetime,
        IsEssential = true,
    };
}
