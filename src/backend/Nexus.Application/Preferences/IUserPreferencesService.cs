using Nexus.Domain.Preferences;

namespace Nexus.Application.Preferences;

/// <summary>
/// The current user's preferences. The user is always the authenticated user from <c>ICurrentUser</c>, so no
/// method takes an owner or user identifier.
/// </summary>
public interface IUserPreferencesService
{
    /// <summary>The saved preferences, or the defaults (with <see cref="UserPreferencesView.IsSaved"/> false) when none exist.</summary>
    Task<UserPreferencesView> GetAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Creates or replaces the preferences. Repeating the same request has the same result. A null time zone keeps the
    /// saved one, so that a change of appearance never clears it.
    /// </summary>
    Task<UserPreferencesView> SaveAsync(
        ThemePreference theme, AccentPreference accent, string? timeZoneId, CancellationToken cancellationToken);
}

public sealed record UserPreferencesView(ThemePreference Theme, AccentPreference Accent, bool IsSaved, string? TimeZoneId = null);
