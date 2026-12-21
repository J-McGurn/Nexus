namespace Nexus.Application.Identity;

/// <summary>
/// The password length rules. Length is <see cref="string.Length"/> (UTF-16 code units) everywhere it is checked.
/// A password is never trimmed, truncated or normalised: the exact string submitted is the string that is hashed.
/// </summary>
public static class PasswordPolicy
{
    public const int MinimumLength = 12;

    /// <summary>The one definition of the maximum, used at registration and at sign-in.</summary>
    public const int MaximumLength = 128;

    public const string TooLongCode = "password_too_long";

    public static string TooShortMessage => $"The password must be at least {MinimumLength} characters.";

    public static string TooLongMessage => $"The password must be at most {MaximumLength} characters.";
}
