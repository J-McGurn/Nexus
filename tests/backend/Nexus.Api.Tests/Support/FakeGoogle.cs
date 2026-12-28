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

    /// <summary>The notification channels that are open, by identifier.</summary>
    public Dictionary<string, (string Calendar, string Token, string Address, string Resource)> Channels { get; } =
        new(StringComparer.Ordinal);

    /// <summary>Calendars that Google does not let anyone watch.</summary>
    public HashSet<string> Unwatchable { get; } = new(StringComparer.Ordinal);

    /// <summary>The clock that channel expiry is counted from.</summary>
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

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

    /// <summary>Answers the next write as unavailable after carrying it out, as when a response is lost.</summary>
    public bool LoseNextWriteResponse { get; set; }

    /// <summary>The event as Google holds it now, or null.</summary>
    public JsonObject? Stored(string calendarId, string id)
    {
        lock (_lock)
        {
            return EventsOf(calendarId).TryGetValue(id, out var found) ? (JsonObject)found.Event.DeepClone() : null;
        }
    }

    public IReadOnlyList<JsonObject> All(string calendarId)
    {
        lock (_lock)
        {
            return [.. EventsOf(calendarId).Values.Select(e => (JsonObject)e.Event.DeepClone())];
        }
    }

    /// <summary>The writes asked of Google, as their method and the part of the address after the calendar.</summary>
    public List<(string Method, string Url, string Body)> Writes()
    {
        lock (_lock)
        {
            return [.. Requests.Where(r => r.Method != "GET" && r.Url.Contains("/calendar/v3/", StringComparison.Ordinal))];
        }
    }

    /// <summary>Adds or changes an event, as if the user did so in Google.</summary>
    public JsonObject Put(string calendarId, JsonObject googleEvent, DateTimeOffset? updated = null)
    {
        lock (_lock)
        {
            var id = googleEvent["id"]!.GetValue<string>();
            _sequence++;
            googleEvent["status"] ??= "confirmed";
            googleEvent["updated"] = updated is { } at ? Written(at) : Stamp(_sequence);
            googleEvent["etag"] = $"\"{_sequence}\"";
            EventsOf(calendarId)[id] = (_sequence, googleEvent);
            return googleEvent;
        }
    }

    /// <summary>Deletes an event: a later read says it is cancelled, with only its identifier.</summary>
    public void Delete(string calendarId, string id, DateTimeOffset? updated = null) =>
        Put(calendarId, new JsonObject { ["id"] = id, ["status"] = "cancelled" }, updated);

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

            var segments = path.Split('/').Select(Uri.UnescapeDataString).ToArray();
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            var method = request.Method.Method;
            var answer = segments switch
            {
                [_, "calendar", "v3", "calendars", var calendar, "events", "watch"] when method == "POST" =>
                    Watch(calendar, (JsonObject)JsonNode.Parse(body)!),
                [_, "calendar", "v3", "channels", "stop"] => Stop((JsonObject)JsonNode.Parse(body)!),
                [_, "calendar", "v3", "calendars", var calendar, "events"] when method == "GET" => Events(calendar, query),
                [_, "calendar", "v3", "calendars", var calendar, "events"] when method == "POST" =>
                    Insert(calendar, (JsonObject)JsonNode.Parse(body)!),
                [_, "calendar", "v3", "calendars", var calendar, "events", var eventId] =>
                    One(method, calendar, eventId, body, request.Headers.IfMatch.FirstOrDefault()?.Tag
                        ?? (request.Headers.TryGetValues("If-Match", out var tags) ? tags.First() : null)),
                [_, "calendar", "v3", "calendars", var calendar, "events", var seriesId, "instances"] =>
                    Instances(calendar, seriesId, query["originalStart"]!),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
            if (method != "GET" && LoseNextWriteResponse)
            {
                LoseNextWriteResponse = false;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            return answer;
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

    private HttpResponseMessage Watch(string calendarId, JsonObject sent)
    {
        if (Unwatchable.Contains(calendarId))
        {
            return Json(new JsonObject { ["error"] = "pushNotSupportedForRequestedResource" }, HttpStatusCode.BadRequest);
        }

        var id = sent["id"]!.GetValue<string>();
        var resource = $"resource-{calendarId}";
        Channels[id] = (calendarId, sent["token"]!.GetValue<string>(), sent["address"]!.GetValue<string>(), resource);
        var lifetime = long.Parse(sent["params"]!["ttl"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        return Json(new JsonObject
        {
            ["id"] = id,
            ["resourceId"] = resource,
            // Google writes this number as text.
            ["expiration"] = Now().AddSeconds(lifetime).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    private HttpResponseMessage Stop(JsonObject sent) =>
        Channels.Remove(sent["id"]!.GetValue<string>())
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage(HttpStatusCode.NotFound);

    private HttpResponseMessage Insert(string calendarId, JsonObject sent)
    {
        var id = sent["id"]!.GetValue<string>();
        if (EventsOf(calendarId).ContainsKey(id))
        {
            return new HttpResponseMessage(HttpStatusCode.Conflict);
        }

        sent["htmlLink"] = $"https://calendar.google.com/calendar/event?eid={id}";
        return Json(Stored(calendarId, Put(calendarId, Cleaned(sent))));
    }

    private JsonObject Stored(string calendarId, JsonObject stored) =>
        (JsonObject)EventsOf(calendarId)[stored["id"]!.GetValue<string>()].Event.DeepClone();

    private HttpResponseMessage One(string method, string calendarId, string id, string body, string? ifMatch)
    {
        var existing = EventsOf(calendarId).TryGetValue(id, out var found) ? found.Event : Occurrence(calendarId, id);
        if (existing is null)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (method == "GET")
        {
            return Json(existing.DeepClone());
        }

        if (method == "DELETE" && existing["status"]!.GetValue<string>() == "cancelled")
        {
            return new HttpResponseMessage(HttpStatusCode.Gone);
        }

        if (ifMatch is not null && existing["etag"]!.GetValue<string>() != ifMatch)
        {
            return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
        }

        var changed = (JsonObject)existing.DeepClone();
        if (method == "DELETE")
        {
            changed["status"] = "cancelled";
            Put(calendarId, changed);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        foreach (var (name, value) in (JsonObject)JsonNode.Parse(body)!)
        {
            changed[name] = value?.DeepClone();
        }

        Put(calendarId, Cleaned(changed));
        return Json(Stored(calendarId, changed));
    }

    // A patch clears what it sends as null.
    private static JsonObject Cleaned(JsonObject googleEvent)
    {
        foreach (var time in new[] { "start", "end", "originalStartTime" })
        {
            if (googleEvent[time] is JsonObject value)
            {
                foreach (var name in value.Where(p => p.Value is null).Select(p => p.Key).ToList())
                {
                    value.Remove(name);
                }
            }
        }

        return googleEvent;
    }

    private HttpResponseMessage Instances(string calendarId, string seriesId, string originalStart)
    {
        var allDay = originalStart.Length == 10;
        var stamp = allDay
            ? originalStart.Replace("-", string.Empty)
            : DateTimeOffset.Parse(originalStart, System.Globalization.CultureInfo.InvariantCulture)
                .ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");
        var id = $"{seriesId}_{stamp}";
        var instance = EventsOf(calendarId).TryGetValue(id, out var found) ? found.Event : Occurrence(calendarId, id);
        return Json(new JsonObject
        {
            ["items"] = instance is null ? [] : new JsonArray(instance.DeepClone()),
        });
    }

    // An occurrence that was never changed: Google knows it by its series and original start.
    private JsonObject? Occurrence(string calendarId, string id)
    {
        var split = id.LastIndexOf('_');
        if (split < 0 || !EventsOf(calendarId).TryGetValue(id[..split], out var series)
            || series.Event["recurrence"] is null)
        {
            return null;
        }

        var stamp = id[(split + 1)..];
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var master = series.Event;
        var instance = (JsonObject)master.DeepClone();
        instance.Remove("recurrence");
        instance["id"] = id;
        instance["recurringEventId"] = id[..split];
        if (stamp.Length == 8)
        {
            var day = DateOnly.ParseExact(stamp, "yyyyMMdd", culture);
            instance["start"] = new JsonObject { ["date"] = day.ToString("yyyy-MM-dd") };
            instance["end"] = new JsonObject { ["date"] = day.AddDays(1).ToString("yyyy-MM-dd") };
            instance["originalStartTime"] = instance["start"]!.DeepClone();
        }
        else
        {
            var at = DateTimeOffset.ParseExact(stamp, "yyyyMMdd'T'HHmmss'Z'", culture, System.Globalization.DateTimeStyles.AssumeUniversal);
            var length = DateTimeOffset.Parse(master["end"]!["dateTime"]!.GetValue<string>(), culture)
                - DateTimeOffset.Parse(master["start"]!["dateTime"]!.GetValue<string>(), culture);
            var zone = master["start"]!["timeZone"]!.GetValue<string>();
            instance["start"] = new JsonObject { ["dateTime"] = Written(at), ["timeZone"] = zone };
            instance["end"] = new JsonObject { ["dateTime"] = Written(at + length), ["timeZone"] = zone };
            instance["originalStartTime"] = instance["start"]!.DeepClone();
        }

        return instance;
    }

    private Dictionary<string, (int Changed, JsonObject Event)> EventsOf(string calendarId) =>
        _events.TryGetValue(calendarId, out var events) ? events : _events[calendarId] = new(StringComparer.Ordinal);

    private readonly DateTimeOffset _began = DateTimeOffset.UtcNow.AddDays(-1);

    private string Stamp(int sequence) => Written(_began.AddSeconds(sequence));

    private static string Written(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    private static HttpResponseMessage Json(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(JsonSerializerOptions.Web), Encoding.UTF8, "application/json") };
}
