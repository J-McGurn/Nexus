using Microsoft.AspNetCore.Authentication;

namespace Nexus.Api.Authentication;

/// <summary>
/// The session rules. The cookie slides, so activity renews it and the renewal rewrites the ticket's issue and
/// expiry times. The absolute maximum therefore uses a value stored in the encrypted ticket at sign-in, which
/// renewal leaves unchanged.
/// </summary>
public static class SessionLifetime
{
    /// <summary>A session that is idle for this long ends.</summary>
    public static readonly TimeSpan Sliding = TimeSpan.FromDays(14);

    /// <summary>A session ends this long after sign-in, however active it is.</summary>
    public static readonly TimeSpan Absolute = TimeSpan.FromDays(30);

    public const string SessionStartedKey = "SessionStartedUtc";

    public static void MarkStarted(AuthenticationProperties properties, DateTimeOffset now) =>
        properties.Items[SessionStartedKey] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// True while the session is within the absolute maximum. A missing or unreadable start time is invalid, so a
    /// cookie that was issued by any other path is rejected and not trusted.
    /// </summary>
    public static bool IsWithinAbsoluteLimit(AuthenticationProperties? properties, DateTimeOffset now)
    {
        if (properties is null
            || !properties.Items.TryGetValue(SessionStartedKey, out var value)
            || !DateTimeOffset.TryParse(
                value,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out var started))
        {
            return false;
        }

        return now - started <= Absolute;
    }
}
