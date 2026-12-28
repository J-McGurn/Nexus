using Microsoft.AspNetCore.Diagnostics;
using Nexus.Api.Common;
using Nexus.Api.RateLimiting;
using Nexus.Api.Security;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Common;
using Nexus.Domain.Calendars;

namespace Nexus.Api.Calendars;

/// <summary>Finishes a connection with what Google sent back to the browser.</summary>
public sealed record CompleteGoogleAuthorisationRequest(string? Code, string? State);

public sealed record GoogleStatusResponse(
    bool Configured, string State, string? AccountLabel, DateTimeOffset? LastSyncUtc, string? LastError, int UnsentChanges)
{
    public static GoogleStatusResponse From(GoogleConnectionStatus status) =>
        new(status.Configured, EnumNames<GoogleConnectionState>.Name(status.State), status.AccountLabel,
            status.LastSyncUtc, status.LastErrorCode, status.UnsentChanges);
}

public sealed record GoogleAuthorisationResponse(string AuthorisationUrl);

public sealed record DisconnectGoogleRequest(bool? Confirm);

public sealed record SelectGoogleCalendarRequest(bool? IsSelected, bool? CanModify, string? Version);

public sealed record NoticeResponse(Guid Id, string Kind, string? Subject, DateTimeOffset CreatedUtc)
{
    public static NoticeResponse From(CalendarNotice notice) =>
        new(notice.Id, EnumNames<SyncNoticeKind>.Name(notice.Kind), notice.Subject, notice.CreatedUtc);
}

public sealed record NoticeListResponse(IReadOnlyList<NoticeResponse> Notices);

public sealed record GoogleCalendarResponse(
    Guid CalendarId,
    string Name,
    string AccessRole,
    bool IsSelected,
    bool IsAvailable,
    string? SyncError,
    DateTimeOffset? LastSyncUtc,
    string Version,
    bool CanModify)
{
    public static GoogleCalendarResponse From(GoogleCalendarModel model) =>
        new(model.CalendarId, model.Name, model.AccessRole, model.IsSelected, model.IsAvailable, model.SyncError,
            model.LastSyncUtc, model.Version, model.CanModify);
}

public sealed record GoogleCalendarListResponse(IReadOnlyList<GoogleCalendarResponse> Calendars);

public static class GoogleEndpoints
{
    public const string CookieName = "Nexus.CalendarAuth";
    public const string ScopeMissingCode = "google_scope_missing";
    public const string FailedCode = "google_authorisation_failed";

    private const string Category = "Nexus.Api.Calendars";
    private const string SettingsPage = "/calendar/settings";

    /// <param name="push">
    /// Whether notifications are configured. When they are not, the endpoint for them does not exist.
    /// </param>
    public static RouteGroupBuilder MapGoogleEndpoints(this RouteGroupBuilder api, bool push)
    {
        if (push)
        {
            api.MapPost("/calendar/google/notifications", NotificationAsync)
                .AllowAnonymous()
                .WithMetadata(new AntiforgeryExemption())
                .RequireRateLimiting(RateLimitingExtensions.CalendarNotificationPolicy)
                .WithName("GoogleCalendarNotification")
                .WithSummary("Where Google says that a watched calendar changed. It carries no event data.")
                .Produces(StatusCodes.Status200OK)
                .Produces(StatusCodes.Status404NotFound);
        }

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

        var notices = api.MapGroup("/calendar")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        notices.MapGet("notices", ListNoticesAsync)
            .WithName("ListCalendarNotices")
            .WithSummary("What the sync did that has not been dismissed, newest first.")
            .Produces<NoticeListResponse>();

        notices.MapPost("notices/{id:guid}/dismiss", DismissNoticeAsync)
            .WithName("DismissCalendarNotice")
            .WithSummary("Dismisses a notice.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        notices.MapPost("events/{id:guid}/retry", RetryAsync)
            .WithName("RetryCalendarEvent")
            .WithSummary("Sends again the changes to an event that Google refused.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        notices.MapPost("events/{id:guid}/discard", DiscardAsync)
            .WithName("DiscardCalendarEventChanges")
            .WithSummary("Gives up the changes to an event that Google does not hold, and reads it from Google again.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    // Google sends headers and no body. The answer has no body either, and an unknown channel and a wrong secret are
    // answered alike. Nothing is read or written here beyond finding whose calendar it is: the worker does the rest.
    private static async Task<IResult> NotificationAsync(
        HttpContext context,
        ICalendarChannelLookup lookup,
        CalendarSyncSignal signal,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (context.Features.Get<IStatusCodePagesFeature>() is { } pages)
        {
            pages.Enabled = false;
        }

        var headers = context.Request.Headers;
        var channel = headers["X-Goog-Channel-ID"].ToString();
        var token = headers["X-Goog-Channel-Token"].ToString();
        var account = channel.Length is > 0 and <= 64 && token.Length is > 0 and <= 256
            ? await lookup.FindAsync(channel, token, cancellationToken)
            : null;
        if (account is null)
        {
            loggerFactory.CreateLogger(Category).LogInformation("A notification for no known channel was refused.");
            return TypedResults.NotFound();
        }

        // The first notification of a channel only says that it is open.
        if (headers["X-Goog-Resource-State"].ToString() != "sync")
        {
            signal.Notify(account);
        }

        return TypedResults.Ok();
    }

    private static async Task<IResult> ListNoticesAsync(ICalendarOutbox outbox, CancellationToken cancellationToken) =>
        TypedResults.Ok(new NoticeListResponse(
            [.. (await outbox.ListNoticesAsync(cancellationToken)).Select(NoticeResponse.From)]));

    private static async Task<IResult> DismissNoticeAsync(
        Guid id, ICalendarOutbox outbox, CancellationToken cancellationToken) =>
        (await outbox.DismissNoticeAsync(id, cancellationToken)).ToNoContent();

    private static async Task<IResult> RetryAsync(
        Guid id, ICalendarOutbox outbox, CalendarSyncSignal signal, CancellationToken cancellationToken)
    {
        var result = await outbox.RetryAsync(id, cancellationToken);
        signal.Wake();
        return result.ToNoContent();
    }

    private static async Task<IResult> DiscardAsync(
        Guid id, ICalendarOutbox outbox, CalendarSyncSignal signal, CancellationToken cancellationToken)
    {
        var result = await outbox.DiscardAsync(id, cancellationToken);
        signal.Wake();
        return result.ToNoContent();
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
        var result = await selection.SelectAsync(
            calendarId, request.IsSelected, request.CanModify, request.Version, cancellationToken);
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
            // Lax, as is usual for the state of a redirect flow. It holds the state value and nothing else.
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
