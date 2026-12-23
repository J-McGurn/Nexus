using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using Nexus.Application.Calendars.Google;

namespace Nexus.Api.Tests.Support;

/// <summary>
/// Google's OAuth and Calendar APIs as an HTTP handler, in the shapes Google documents, so that no test makes a
/// network call. It serves one Google account: its calendars, their events, paging, sync tokens and revocation.
/// </summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public const string Code = "test-authorisation-code";
    public const string Primary = "owner@example.test";

    private readonly Lock _lock = new();
    private int _sequence;
    private string? _challenge;

    public string RefreshToken { get; set; } = $"refresh-{Guid.NewGuid():N}";

    public string AccessToken { get; } = $"access-{Guid.NewGuid():N}";

    public List<string> Granted { get; set; } = [.. GoogleScopes.All];

    public bool Revoked { get; set; }

    /// <summary>How many events a page holds.</summary>
    public int PageSize { get; set; } = 100;

    /// <summary>Sync tokens given before this are refused with 410.</summary>
    private int _expiredBefore;

    public List<JsonObject> Calendars { get; } =
    [
        Calendar(Primary, Primary, "owner", primary: true),
        Calendar("work@example.test", "Work", "writer"),
        Calendar("holidays@example.test", "Holidays", "reader"),
    ];

    // Each calendar's events by identifier, with the step at which each last changed.
    private readonly Dictionary<string, Dictionary<string, (int Changed, JsonObject Event)>> _events = new(StringComparer.Ordinal);

    /// <summary>Every request, as its method, address and form or body.</summary>
    public List<(string Method, string Url, string Body)> Requests { get; } = [];

    /// <summary>Answers the next request whose address contains the text with this status, instead.</summary>
    public List<(string Contains, HttpStatusCode Status, string Body)> Failures { get; } = [];

    public static JsonObject Calendar(string id, string summary, string role, bool primary = false) =>
        new() { ["id"] = id, ["summary"] = summary, ["accessRole"] = role, ["primary"] = primary };

    /// <summary>Takes the authorisation address the application sends the browser to, as Google's consent page would.</summary>
    public (string State, IReadOnlyDictionary<string, string> Parameters) Consent(string authorisationUrl)
    {
        var query = HttpUtility.ParseQueryString(new Uri(authorisationUrl).Query);
        var parameters = query.AllKeys.ToDictionary(key => key!, key => query[key]!);
        _challenge = parameters["code_challenge"];
        return (parameters["state"], parameters);
    }

    /// <summary>Adds or changes an event, as if the user did so in Google.</summary>
    public JsonObject Put(string calendarId, JsonObject googleEvent)
    {
        lock (_lock)
        {
            var id = googleEvent["id"]!.GetValue<string>();
            _sequence++;
            googleEvent["status"] ??= "confirmed";
            googleEvent["updated"] = Stamp(_sequence);
            googleEvent["etag"] = $"\"{_sequence}\"";
            EventsOf(calendarId)[id] = (_sequence, googleEvent);
            return googleEvent;
        }
    }

    /// <summary>Deletes an event: a later read says it is cancelled, with only its identifier.</summary>
    public void Delete(string calendarId, string id) =>
        Put(calendarId, new JsonObject { ["id"] = id, ["status"] = "cancelled" });

    public void ExpireSyncTokens()
    {
        lock (_lock)
        {
            _expiredBefore = ++_sequence;
        }
    }

    /// <summary>Removes an event without trace, as Google does once a deletion is old.</summary>
    public void Forget(string calendarId, string id)
    {
        lock (_lock)
        {
            EventsOf(calendarId).Remove(id);
        }
    }

    public static JsonObject Timed(string id, string summary, string start, string end, string zone = "Europe/London") =>
        new()
        {
            ["id"] = id,
            ["summary"] = summary,
            ["start"] = new JsonObject { ["dateTime"] = start, ["timeZone"] = zone },
            ["end"] = new JsonObject { ["dateTime"] = end, ["timeZone"] = zone },
            ["htmlLink"] = $"https://calendar.google.com/calendar/event?eid={id}",
        };

    public static JsonObject AllDay(string id, string summary, string start, string end) =>
        new()
        {
            ["id"] = id,
            ["summary"] = summary,
            ["start"] = new JsonObject { ["date"] = start },
            ["end"] = new JsonObject { ["date"] = end },
        };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_lock)
        {
            Requests.Add((request.Method.Method, url, body));
            var failure = Failures.FindIndex(f => url.Contains(f.Contains, StringComparison.Ordinal));
            if (failure >= 0)
            {
                var (_, status, text) = Failures[failure];
                Failures.RemoveAt(failure);
                return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
            }

            if (url.StartsWith("https://oauth2.googleapis.com/token", StringComparison.Ordinal))
            {
                return Token(HttpUtility.ParseQueryString(body));
            }

            if (url.StartsWith("https://oauth2.googleapis.com/revoke", StringComparison.Ordinal))
            {
                return Json(new JsonObject());
            }

            if (request.Headers.Authorization?.Parameter != AccessToken)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            var path = request.RequestUri.AbsolutePath;
            if (path.EndsWith("/users/me/calendarList", StringComparison.Ordinal))
            {
                return Json(new JsonObject { ["items"] = new JsonArray([.. Calendars.Select(c => c.DeepClone())]) });
            }

            var segments = path.Split('/');
            return segments is [_, "calendar", "v3", "calendars", var id, "events"]
                ? Events(Uri.UnescapeDataString(id), HttpUtility.ParseQueryString(request.RequestUri.Query))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private HttpResponseMessage Token(System.Collections.Specialized.NameValueCollection form)
    {
        if (form["grant_type"] == "authorization_code")
        {
            var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"] ?? string.Empty)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return form["code"] == Code && challenge == _challenge
                ? Json(new JsonObject
                {
                    ["access_token"] = AccessToken,
                    ["refresh_token"] = RefreshToken,
                    ["scope"] = string.Join(' ', Granted),
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 3599,
                })
                : Error("invalid_grant");
        }

        return !Revoked && form["refresh_token"] == RefreshToken
            ? Json(new JsonObject { ["access_token"] = AccessToken, ["token_type"] = "Bearer", ["expires_in"] = 3599 })
            : Error("invalid_grant");

        static HttpResponseMessage Error(string error) => Json(new JsonObject { ["error"] = error }, HttpStatusCode.BadRequest);
    }

    private HttpResponseMessage Events(string calendarId, System.Collections.Specialized.NameValueCollection query)
    {
        var since = 0;
        if (query["syncToken"] is { } token)
        {
            since = int.Parse(token["sync-".Length..], System.Globalization.CultureInfo.InvariantCulture);
            if (since < _expiredBefore)
            {
                return new HttpResponseMessage(HttpStatusCode.Gone);
            }
        }

        var all = EventsOf(calendarId).Values
            .Where(e => e.Changed > since)
            // A full read of a calendar leaves out what was deleted outright, as Google does in time.
            .OrderBy(e => e.Changed)
            .Select(e => e.Event)
            .ToList();
        var from = query["pageToken"] is { } page ? int.Parse(page, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var answer = new JsonObject
        {
            ["timeZone"] = "Europe/London",
            ["items"] = new JsonArray([.. all.Skip(from).Take(PageSize).Select(e => e.DeepClone())]),
        };
        if (from + PageSize < all.Count)
        {
            answer["nextPageToken"] = (from + PageSize).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            answer["nextSyncToken"] = $"sync-{_sequence}";
        }

        return Json(answer);
    }

    private Dictionary<string, (int Changed, JsonObject Event)> EventsOf(string calendarId) =>
        _events.TryGetValue(calendarId, out var events) ? events : _events[calendarId] = new(StringComparer.Ordinal);

    private static string Stamp(int sequence) =>
        new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(sequence).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static HttpResponseMessage Json(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(JsonSerializerOptions.Web), Encoding.UTF8, "application/json") };
}
