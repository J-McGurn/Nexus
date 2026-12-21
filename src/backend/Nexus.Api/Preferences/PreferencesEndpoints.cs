using Nexus.Application.Preferences;
using Nexus.Domain.Preferences;

namespace Nexus.Api.Preferences;

/// <summary>The request body. It carries only the two values. There is no owner or user identifier, and none is read.</summary>
public sealed record UpdatePreferencesRequest(string? Theme, string? Accent);

public sealed record PreferencesResponse(string Theme, string Accent, bool IsSaved);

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
            .WithSummary("The current user's appearance preferences, or the defaults when none are saved.");

        preferences.MapPut("", PutAsync)
            .WithName("PutPreferences")
            .WithSummary("Saves the current user's appearance preferences.");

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

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var saved = await service.SaveAsync(Themes[request.Theme!], Accents[request.Accent!], cancellationToken);
        return TypedResults.Ok(ToResponse(saved));
    }

    private static PreferencesResponse ToResponse(UserPreferencesView view) =>
        new(Name(Themes, view.Theme), Name(Accents, view.Accent), view.IsSaved);

    private static string Name<T>(IReadOnlyDictionary<string, T> names, T value) where T : struct, Enum =>
        names.First(pair => EqualityComparer<T>.Default.Equals(pair.Value, value)).Key;
}
