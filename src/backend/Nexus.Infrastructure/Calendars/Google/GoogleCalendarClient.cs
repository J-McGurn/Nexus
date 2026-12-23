using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Nexus.Application.Calendars.Google;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// The OAuth client of this installation, from <c>Google:Calendar</c>. The secret belongs in user secrets or the
/// environment, never in a committed file.
/// </summary>
public sealed class GoogleOptions
{
    public const string SectionName = "Google:Calendar";

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    /// <summary>The callback's address as the browser sees it, registered with Google and matched exactly.</summary>
    public string? RedirectUri { get; set; }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(RedirectUri);

    /// <summary>Whether nothing is configured, or everything is.</summary>
    public bool IsValid() =>
        string.IsNullOrWhiteSpace(ClientId) && string.IsNullOrWhiteSpace(ClientSecret)
        || (IsComplete && Uri.TryCreate(RedirectUri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https");
}

/// <summary>
/// Google's OAuth and Calendar APIs over HTTP. No message or exception from here carries a token, a code, a calendar
/// identifier or an address, and the client's request logging is switched off where it is registered.
/// </summary>
public sealed class GoogleCalendarClient(HttpClient http, IOptions<GoogleOptions> options) : IGoogleCalendarClient
{
    private const string AuthorisationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevocationEndpoint = "https://oauth2.googleapis.com/revoke";
    private const string Api = "https://www.googleapis.com/calendar/v3";

    public bool IsConfigured => options.Value.IsComplete;

    public Uri AuthorisationUrl(string state, string codeChallenge) =>
        new(AuthorisationEndpoint + Query(
            ("client_id", options.Value.ClientId),
            ("redirect_uri", options.Value.RedirectUri),
            ("response_type", "code"),
            ("scope", string.Join(' ', GoogleScopes.All)),
            ("state", state),
            ("code_challenge", codeChallenge),
            ("code_challenge_method", "S256"),
            // A refresh token, given again on every connection.
            ("access_type", "offline"),
            ("prompt", "consent")));

    public async Task<GoogleTokens> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken)
    {
        using var body = await TokenAsync(
            [
                ("code", code),
                ("client_id", options.Value.ClientId!),
                ("client_secret", options.Value.ClientSecret!),
                ("redirect_uri", options.Value.RedirectUri!),
                ("grant_type", "authorization_code"),
                ("code_verifier", codeVerifier),
            ],
            cancellationToken);
        return new GoogleTokens(
            Required(body.RootElement, "access_token"),
            Optional(body.RootElement, "refresh_token"),
            Optional(body.RootElement, "scope")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? []);
    }

    public async Task<string> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        using var body = await TokenAsync(
            [
                ("client_id", options.Value.ClientId!),
                ("client_secret", options.Value.ClientSecret!),
                ("refresh_token", refreshToken),
                ("grant_type", "refresh_token"),
            ],
            cancellationToken);
        return Required(body.RootElement, "access_token");
    }

    public async Task RevokeAsync(string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RevocationEndpoint)
        {
            Content = new FormUrlEncodedContent([new("token", token)]),
        };
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new GoogleApiException(Failure(response.StatusCode));
        }
    }

    public async Task<IReadOnlyList<GoogleCalendarEntry>> ListCalendarsAsync(
        string accessToken, CancellationToken cancellationToken)
    {
        var calendars = new List<GoogleCalendarEntry>();
        string? page = null;
        do
        {
            var list = await GetAsync<CalendarListDto>(
                accessToken, $"{Api}/users/me/calendarList" + Query(("maxResults", "250"), ("pageToken", page)), cancellationToken);
            calendars.AddRange((list.Items ?? [])
                .Where(item => item.Id is not null && item.Deleted != true)
                .Select(item => new GoogleCalendarEntry(
                    item.Id!, item.SummaryOverride ?? item.Summary ?? "Google calendar", item.AccessRole ?? "reader",
                    item.Primary == true)));
            page = list.NextPageToken;
        }
        while (page is not null);

        return calendars;
    }

    public async Task<GoogleEventsPage> ListEventsAsync(
        string accessToken,
        string calendarId,
        string? syncToken,
        string? pageToken,
        CancellationToken cancellationToken)
    {
        var list = await GetAsync<EventListDto>(
            accessToken,
            $"{Api}/calendars/{Uri.EscapeDataString(calendarId)}/events" + Query(
                ("maxResults", "2500"),
                ("showDeleted", "true"),
                ("singleEvents", "false"),
                ("syncToken", syncToken),
                ("pageToken", pageToken)),
            cancellationToken);

        return new GoogleEventsPage(
            [.. (list.Items ?? []).Where(item => item.Id is not null).Select(item => new GoogleEvent(
                item.Id!, item.Status ?? "confirmed", item.Summary, item.Description, item.Location,
                item.Start, item.End, item.Recurrence ?? [], item.RecurringEventId, item.OriginalStartTime,
                item.Etag, item.Updated, item.HtmlLink))],
            list.TimeZone,
            list.NextPageToken,
            list.NextSyncToken);
    }

    private async Task<JsonDocument> TokenAsync((string Name, string Value)[] form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))),
        };
        using var response = await SendAsync(request, cancellationToken);
        JsonDocument body;
        try
        {
            body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }
        catch (JsonException exception)
        {
            throw new GoogleApiException(GoogleFailure.Unavailable, exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return body;
        }

        using (body)
        {
            throw new GoogleApiException(
                body.RootElement.ValueKind == JsonValueKind.Object && Optional(body.RootElement, "error") == "invalid_grant"
                    ? GoogleFailure.InvalidGrant
                    : Failure(response.StatusCode));
        }
    }

    private async Task<T> GetAsync<T>(string accessToken, string address, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // A 403 is a limit or a refusal, told apart by its reason.
            var limited = response.StatusCode == HttpStatusCode.Forbidden
                && (await response.Content.ReadAsStringAsync(cancellationToken)) is var text
                && (text.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("quotaExceeded", StringComparison.Ordinal)
                    || text.Contains("usageLimits", StringComparison.Ordinal));
            throw new GoogleApiException(limited ? GoogleFailure.RateLimited : Failure(response.StatusCode));
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(
                    await response.Content.ReadAsStreamAsync(cancellationToken), JsonSerializerOptions.Web, cancellationToken)
                ?? throw new GoogleApiException(GoogleFailure.Unavailable);
        }
        catch (JsonException exception)
        {
            throw new GoogleApiException(GoogleFailure.Unavailable, exception);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new GoogleApiException(GoogleFailure.Unavailable, exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The client's own time limit.
            throw new GoogleApiException(GoogleFailure.Unavailable, exception);
        }
    }

    private static GoogleFailure Failure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => GoogleFailure.Unauthorized,
        HttpStatusCode.Forbidden => GoogleFailure.Forbidden,
        HttpStatusCode.NotFound => GoogleFailure.NotFound,
        HttpStatusCode.Gone => GoogleFailure.SyncTokenExpired,
        HttpStatusCode.TooManyRequests => GoogleFailure.RateLimited,
        >= HttpStatusCode.InternalServerError => GoogleFailure.Unavailable,
        _ => GoogleFailure.Rejected,
    };

    private static string Query(params (string Name, string? Value)[] values) =>
        "?" + string.Join('&', values
            .Where(value => value.Value is not null)
            .Select(value => $"{value.Name}={Uri.EscapeDataString(value.Value!)}"));

    private static string Required(JsonElement body, string name) =>
        Optional(body, name) ?? throw new GoogleApiException(GoogleFailure.Unavailable);

    private static string? Optional(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record CalendarListDto(List<CalendarDto>? Items, string? NextPageToken);

    private sealed record CalendarDto(
        string? Id, string? Summary, string? SummaryOverride, string? AccessRole, bool? Primary, bool? Deleted);

    private sealed record EventListDto(List<EventDto>? Items, string? TimeZone, string? NextPageToken, string? NextSyncToken);

    private sealed record EventDto(
        string? Id,
        string? Status,
        string? Summary,
        string? Description,
        string? Location,
        GoogleEventTime? Start,
        GoogleEventTime? End,
        List<string>? Recurrence,
        string? RecurringEventId,
        GoogleEventTime? OriginalStartTime,
        string? Etag,
        DateTimeOffset? Updated,
        string? HtmlLink);
}
