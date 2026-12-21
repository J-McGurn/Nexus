using Nexus.Domain.Ownership;

namespace Nexus.Domain.Preferences;

/// <summary>
/// The appearance preferences of one user. There is one record per user, and its key is the owner's identifier,
/// assigned by the server from the authenticated user and never chosen by a client.
/// </summary>
public sealed class UserPreferences : IOwnedByUser
{
    public static readonly ThemePreference DefaultTheme = ThemePreference.System;
    public static readonly AccentPreference DefaultAccent = AccentPreference.Blue;

    private UserPreferences()
    {
    }

    public UserPreferences(Guid ownerId, ThemePreference theme, AccentPreference accent, DateTimeOffset updatedUtc)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A preferences record needs an owner.", nameof(ownerId));
        }

        OwnerId = ownerId;
        Theme = theme;
        Accent = accent;
        UpdatedUtc = updatedUtc;
    }

    /// <summary>The owner, which is also the key of the record.</summary>
    public Guid OwnerId { get; private set; }

    public ThemePreference Theme { get; private set; }

    public AccentPreference Accent { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }
}
