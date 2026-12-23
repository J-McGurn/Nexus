using Nexus.Api.Common;
using Nexus.Application.Preferences;
using Nexus.Domain.Preferences;
using Nexus.Domain.Time;

namespace Nexus.Api.Preferences;

/// <summary>
/// The request body. There is no owner or user identifier, and none is read. A time zone that is left out keeps the
/// saved one.
/// </summary>
public sealed record UpdatePreferencesRequest(string? Theme, string? Accent, string? TimeZoneId = null);

public sealed record PreferencesResponse(string Theme, string Accent, bool IsSaved, string? TimeZoneId);

public static class PreferencesEndpoints
{
    private static readonly IReadOnlyDictionary<string, ThemePreference> Themes = new Dictionary<string, ThemePreference>
    {
        ["system"] = ThemePreference.System,
        ["light"] = ThemePreference.Light,
        ["dark"] = ThemePreference.Dark,
    };

    private static readonly IReadOnlyDictionary<string, AccentPreference> Accents = new Dictionary<string, AccentPreference>
    {
        ["blue"] = AccentPreference.Blue,
        ["teal"] = AccentPreference.Teal,
        ["violet"] = AccentPreference.Violet,
        ["rose"] = AccentPreference.Rose,
    };

    /// <summary>Maps <c>/me/preferences</c> on the group of <c>/me</c>, which requires authentication.</summary>
    public static RouteGroupBuilder MapPreferencesEndpoints(this RouteGroupBuilder me)
    {
        var preferences = me.MapGroup("/preferences");

        preferences.MapGet("", GetAsync)
            .WithName("GetPreferences")
            .WithSummary("The current user's appearance preferences and time zone, or the defaults when none are saved.");

        preferences.MapPut("", PutAsync)
            .WithName("PutPreferences")
            .WithSummary("Saves the current user's appearance preferences and, when given, time zone.");

        return me;
    }

    private static async Task<IResult> GetAsync(IUserPreferencesService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(ToResponse(await service.GetAsync(cancellationToken)));

    private static async Task<IResult> PutAsync(
        UpdatePreferencesRequest request, IUserPreferencesService service, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Theme is null || !Themes.TryGetValue(request.Theme, out var theme))
        {
            errors["theme"] = [$"The theme must be one of: {string.Join(", ", Themes.Keys)}."];
        }

        if (request.Accent is null || !Accents.TryGetValue(request.Accent, out var accent))
        {
            errors["accent"] = [$"The accent must be one of: {string.Join(", ", Accents.Keys)}."];
        }

        string? timeZoneId = null;
        if (request.TimeZoneId is not null)
        {
            if (TimeZones.TryFind(request.TimeZoneId, out var zone))
            {
                timeZoneId = zone.Id;
            }
            else
            {
                errors["timeZoneId"] = [CalendarProblems.InvalidTimeZoneMessage];
            }
        }

        if (errors.Count > 0)
        {
            return errors.ContainsKey("timeZoneId")
                ? CalendarProblems.InvalidTimeZone(errors)
                : TypedResults.ValidationProblem(errors);
        }

        var saved = await service.SaveAsync(Themes[request.Theme!], Accents[request.Accent!], timeZoneId, cancellationToken);
        return TypedResults.Ok(ToResponse(saved));
    }

    private static PreferencesResponse ToResponse(UserPreferencesView view) =>
        new(Name(Themes, view.Theme), Name(Accents, view.Accent), view.IsSaved, view.TimeZoneId);

    private static string Name<T>(IReadOnlyDictionary<string, T> names, T value) where T : struct, Enum =>
        names.First(pair => EqualityComparer<T>.Default.Equals(pair.Value, value)).Key;
}
