namespace Nexus.Application.Calendars.Google;

/// <summary>The permissions NEXUS asks Google for, and no others.</summary>
public static class GoogleScopes
{
    public const string CalendarList = "https://www.googleapis.com/auth/calendar.calendarlist.readonly";
    public const string Events = "https://www.googleapis.com/auth/calendar.events";

    public static readonly IReadOnlyList<string> All = [CalendarList, Events];
}

/// <param name="RefreshToken">Given when a connection is made, and null when an access token is renewed.</param>
public sealed record GoogleTokens(string AccessToken, string? RefreshToken, IReadOnlyList<string> Scopes);

public sealed record GoogleCalendarEntry(string Id, string Name, string AccessRole, bool Primary);

/// <summary>Either a date, for an all-day event, or a moment with its offset.</summary>
public sealed record GoogleEventTime(DateOnly? Date, DateTimeOffset? DateTime, string? TimeZone);

/// <summary>
/// An event as Google holds it. A deleted one may carry only its identifier, and for an occurrence of a series the
/// series and the original start.
/// </summary>
public sealed record GoogleEvent(
    string Id,
    string Status,
    string? Summary,
    string? Description,
    string? Location,
    GoogleEventTime? Start,
    GoogleEventTime? End,
    IReadOnlyList<string> Recurrence,
    string? RecurringEventId,
    GoogleEventTime? OriginalStartTime,
    string? Etag,
    DateTimeOffset? Updated,
    string? HtmlLink)
{
    public const string Cancelled = "cancelled";

    /// <summary>The guests besides the user, rooms not counted. Nothing else about them is taken.</summary>
    public int GuestCount { get; init; }
}

/// <param name="TimeZone">The calendar's zone, for an event that names none.</param>
public sealed record GoogleEventsPage(
    IReadOnlyList<GoogleEvent> Items, string? TimeZone, string? NextPageToken, string? NextSyncToken);

public enum GoogleFailure
{
    /// <summary>The grant was revoked or has expired: the user has to connect again.</summary>
    InvalidGrant,
    Unauthorized,
    Forbidden,
    RateLimited,
    NotFound,
    SyncTokenExpired,
    Unavailable,
    Rejected,

    /// <summary>An event with this identifier already exists.</summary>
    Duplicate,

    /// <summary>The event changed since the version that was named.</summary>
    Changed,
}

/// <summary>A call to Google failed. It says how, and carries nothing of the request, which may name the user.</summary>
public sealed class GoogleApiException(GoogleFailure failure, Exception? inner = null)
    : Exception($"A call to Google failed: {failure}.", inner)
{
    public GoogleFailure Failure { get; } = failure;
}

/// <summary>
/// An event, or the parts of one, as they are sent to Google. A part that is null is not sent, and Google keeps what
/// it has. Empty text clears a field.
/// </summary>
public sealed record GoogleEventWrite
{
    public string? Id { get; init; }

    public string? Status { get; init; }

    public string? Summary { get; init; }

    public string? Description { get; init; }

    public string? Location { get; init; }

    public GoogleEventTime? Start { get; init; }

    public GoogleEventTime? End { get; init; }

    /// <summary>The series' rule lines. Empty stops the event repeating.</summary>
    public IReadOnlyList<string>? Recurrence { get; init; }
}

/// <summary>A channel Google opened.</summary>
public sealed record GoogleChannel(string ResourceId, DateTimeOffset ExpiresUtc);

/// <summary>Every call to Google. It returns Application models, never Google's own types.</summary>
public interface IGoogleCalendarClient
{
    /// <summary>False until a client identifier, secret and redirect address are configured.</summary>
    bool IsConfigured { get; }

    Uri AuthorisationUrl(string state, string codeChallenge);

    Task<GoogleTokens> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken);

    Task<string> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken);

    Task RevokeAsync(string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<GoogleCalendarEntry>> ListCalendarsAsync(string accessToken, CancellationToken cancellationToken);

    /// <summary>
    /// One page of a calendar's events, series and their changed occurrences as Google holds them, deletions included.
    /// With a sync token, only what changed since it was given.
    /// </summary>
    Task<GoogleEventsPage> ListEventsAsync(
        string accessToken,
        string calendarId,
        string? syncToken,
        string? pageToken,
        CancellationToken cancellationToken);

    /// <summary>One event, or null when there is none. A deleted one can still be returned, as cancelled.</summary>
    Task<GoogleEvent?> GetEventAsync(
        string accessToken, string calendarId, string eventId, CancellationToken cancellationToken);

    /// <summary>The occurrence of a series that was, or is, at this original start, or null.</summary>
    Task<GoogleEvent?> FindInstanceAsync(
        string accessToken,
        string calendarId,
        string seriesId,
        GoogleEventTime originalStart,
        CancellationToken cancellationToken);

    /// <summary>Creates an event under the identifier it carries. Nobody is told by Google.</summary>
    Task<GoogleEvent> InsertEventAsync(
        string accessToken, string calendarId, GoogleEventWrite write, CancellationToken cancellationToken);

    /// <summary>Changes the parts that are given, if the event is still at <paramref name="etag"/>.</summary>
    Task<GoogleEvent> PatchEventAsync(
        string accessToken,
        string calendarId,
        string eventId,
        GoogleEventWrite write,
        string? etag,
        CancellationToken cancellationToken);

    Task DeleteEventAsync(
        string accessToken, string calendarId, string eventId, string? etag, CancellationToken cancellationToken);

    /// <summary>
    /// Asks Google to post a notification to <paramref name="address"/>, carrying <paramref name="token"/>, when a
    /// calendar's events change.
    /// </summary>
    Task<GoogleChannel> WatchAsync(
        string accessToken,
        string calendarId,
        string channelId,
        string token,
        string address,
        TimeSpan lifetime,
        CancellationToken cancellationToken);

    Task StopChannelAsync(string accessToken, string channelId, string resourceId, CancellationToken cancellationToken);
}
