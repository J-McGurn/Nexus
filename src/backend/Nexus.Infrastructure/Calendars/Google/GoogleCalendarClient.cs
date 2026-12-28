using System.Net;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
            [.. (list.Items ?? []).Where(item => item.Id is not null).Select(Event)],
            list.TimeZone,
            list.NextPageToken,
            list.NextSyncToken);
    }

    public async Task<GoogleEvent?> GetEventAsync(
        string accessToken, string calendarId, string eventId, CancellationToken cancellationToken)
    {
        try
        {
            return Event(await GetAsync<EventDto>(accessToken, EventAddress(calendarId, eventId), cancellationToken));
        }
        catch (GoogleApiException exception)
            when (exception.Failure is GoogleFailure.NotFound or GoogleFailure.SyncTokenExpired)
        {
            // 404, or 410 for one that is gone.
            return null;
        }
    }

    public async Task<GoogleEvent?> FindInstanceAsync(
        string accessToken,
        string calendarId,
        string seriesId,
        GoogleEventTime originalStart,
        CancellationToken cancellationToken)
    {
        var start = originalStart.Date is { } date
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : originalStart.DateTime!.Value.ToString("yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture);
        try
        {
            var list = await GetAsync<EventListDto>(
                accessToken,
                EventAddress(calendarId, seriesId) + "/instances" + Query(("originalStart", start), ("showDeleted", "true")),
                cancellationToken);
            return list.Items?.Where(item => item.Id is not null).Select(Event).FirstOrDefault();
        }
        catch (GoogleApiException exception)
            when (exception.Failure is GoogleFailure.NotFound or GoogleFailure.SyncTokenExpired)
        {
            return null;
        }
    }

    public Task<GoogleEvent> InsertEventAsync(
        string accessToken, string calendarId, GoogleEventWrite write, CancellationToken cancellationToken) =>
        WriteAsync(
            HttpMethod.Post, accessToken, $"{Api}/calendars/{Uri.EscapeDataString(calendarId)}/events", write, null,
            cancellationToken);

    public Task<GoogleEvent> PatchEventAsync(
        string accessToken,
        string calendarId,
        string eventId,
        GoogleEventWrite write,
        string? etag,
        CancellationToken cancellationToken) =>
        WriteAsync(HttpMethod.Patch, accessToken, EventAddress(calendarId, eventId), write, etag, cancellationToken);

    public async Task DeleteEventAsync(
        string accessToken, string calendarId, string eventId, string? etag, CancellationToken cancellationToken)
    {
        using var request = Authorised(
            HttpMethod.Delete, EventAddress(calendarId, eventId) + Query(("sendUpdates", "none")), accessToken, etag);
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await FailedAsync(response, cancellationToken);
        }
    }

    public async Task<GoogleChannel> WatchAsync(
        string accessToken,
        string calendarId,
        string channelId,
        string token,
        string address,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        using var request = Authorised(
            HttpMethod.Post, $"{Api}/calendars/{Uri.EscapeDataString(calendarId)}/events/watch", accessToken, etag: null);
        var body = new JsonObject
        {
            ["id"] = channelId,
            ["type"] = "web_hook",
            ["address"] = address,
            ["token"] = token,
            ["params"] = new JsonObject { ["ttl"] = ((long)lifetime.TotalSeconds).ToString(CultureInfo.InvariantCulture) },
        };
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await FailedAsync(response, cancellationToken);
        }

        var channel = await ReadAsync<ChannelDto>(response, cancellationToken);
        return channel is { ResourceId: { } resource, Expiration: { } expiration }
            ? new GoogleChannel(resource, DateTimeOffset.FromUnixTimeMilliseconds(expiration))
            : throw new GoogleApiException(GoogleFailure.Unavailable);
    }

    public async Task StopChannelAsync(
        string accessToken, string channelId, string resourceId, CancellationToken cancellationToken)
    {
        using var request = Authorised(HttpMethod.Post, $"{Api}/channels/stop", accessToken, etag: null);
        var body = new JsonObject { ["id"] = channelId, ["resourceId"] = resourceId };
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await FailedAsync(response, cancellationToken);
        }
    }

    private async Task<GoogleEvent> WriteAsync(
        HttpMethod method,
        string accessToken,
        string address,
        GoogleEventWrite write,
        string? etag,
        CancellationToken cancellationToken)
    {
        // Google sends no invitation and no notice of a change that NEXUS makes.
        using var request = Authorised(method, address + Query(("sendUpdates", "none")), accessToken, etag);
        request.Content = new StringContent(Body(write).ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await FailedAsync(response, cancellationToken);
        }

        return Event(await ReadAsync<EventDto>(response, cancellationToken));
    }

    private static JsonObject Body(GoogleEventWrite write)
    {
        var body = new JsonObject();
        if (write.Id is not null)
        {
            body["id"] = write.Id;
        }

        if (write.Status is not null)
        {
            body["status"] = write.Status;
        }

        if (write.Summary is not null)
        {
            body["summary"] = write.Summary;
        }

        if (write.Description is not null)
        {
            body["description"] = write.Description;
        }

        if (write.Location is not null)
        {
            body["location"] = write.Location;
        }

        if (write.Start is not null)
        {
            body["start"] = Time(write.Start);
        }

        if (write.End is not null)
        {
            body["end"] = Time(write.End);
        }

        if (write.Recurrence is not null)
        {
            body["recurrence"] = new JsonArray([.. write.Recurrence.Select(line => JsonValue.Create(line))]);
        }

        return body;

        // The form that is not used is sent as null, so that a patch from timed to all-day, or back, clears it.
        static JsonObject Time(GoogleEventTime time) => new()
        {
            ["date"] = time.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["dateTime"] = time.DateTime?.ToString("yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture),
            ["timeZone"] = time.TimeZone,
        };
    }

    private static string EventAddress(string calendarId, string eventId) =>
        $"{Api}/calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}";

    private static HttpRequestMessage Authorised(HttpMethod method, string address, string accessToken, string? etag)
    {
        var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        return request;
    }

    private static GoogleEvent Event(EventDto item) =>
        new(
            item.Id!, item.Status ?? "confirmed", item.Summary, item.Description, item.Location,
            item.Start, item.End, item.Recurrence ?? [], item.RecurringEventId, item.OriginalStartTime,
            item.Etag, item.Updated, item.HtmlLink)
        {
            GuestCount = item.Attendees?.Count(guest => guest.Self != true && guest.Resource != true) ?? 0,
        };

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
        using var request = Authorised(HttpMethod.Get, address, accessToken, etag: null);
        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await FailedAsync(response, cancellationToken);
        }

        return await ReadAsync<T>(response, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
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

    private static async Task<GoogleApiException> FailedAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        // A 403 is a limit or a refusal, told apart by its reason.
        var limited = response.StatusCode == HttpStatusCode.Forbidden
            && (await response.Content.ReadAsStringAsync(cancellationToken)) is var text
            && (text.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase)
                || text.Contains("quotaExceeded", StringComparison.Ordinal)
                || text.Contains("usageLimits", StringComparison.Ordinal));
        return new GoogleApiException(limited ? GoogleFailure.RateLimited : Failure(response.StatusCode));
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
        HttpStatusCode.Conflict => GoogleFailure.Duplicate,
        HttpStatusCode.PreconditionFailed => GoogleFailure.Changed,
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
        string? HtmlLink,
        List<AttendeeDto>? Attendees);

    // Google writes the expiry as text holding milliseconds, which the web defaults read as a number.
    private sealed record ChannelDto(string? ResourceId, long? Expiration);

    // Who a guest is, is deliberately not read.
    private sealed record AttendeeDto(bool? Self, bool? Resource);
}
