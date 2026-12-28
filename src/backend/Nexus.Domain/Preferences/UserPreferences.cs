using Nexus.Domain.Ownership;

namespace Nexus.Domain.Preferences;

/// <summary>
/// The preferences of one user: appearance, and the time zone that the calendar uses. There is one record per user, and its key is the owner's identifier,
/// assigned by the server from the authenticated user and never chosen by a client.
/// </summary>
public sealed class UserPreferences : IOwnedByUser
{
    public static readonly ThemePreference DefaultTheme = ThemePreference.System;
    public static readonly AccentPreference DefaultAccent = AccentPreference.Blue;

    private UserPreferences()
    {
    }

    public UserPreferences(
        Guid ownerId, ThemePreference theme, AccentPreference accent, DateTimeOffset updatedUtc, string? timeZoneId = null)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A preferences record needs an owner.", nameof(ownerId));
        }

        OwnerId = ownerId;
        Theme = theme;
        Accent = accent;
        UpdatedUtc = updatedUtc;
        TimeZoneId = timeZoneId;
    }

    /// <summary>The owner, which is also the key of the record.</summary>
    public Guid OwnerId { get; private set; }

    public ThemePreference Theme { get; private set; }

    public AccentPreference Accent { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    /// <summary>The IANA name of the user's time zone. Null until the user has opened the calendar.</summary>
    public string? TimeZoneId { get; private set; }
}
