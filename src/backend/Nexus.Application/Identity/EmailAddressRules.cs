namespace Nexus.Application.Identity;

/// <summary>
/// The rules for an email address used as a user name. They are deliberately simple: the address is not verified
/// in M3, so the check only catches typing mistakes and the database enforces uniqueness.
/// <list type="bullet">
/// <item>Surrounding white space is removed. Nothing inside the address is altered.</item>
/// <item>The case the user typed is kept, and uniqueness ignores case through Identity's normalised user name.</item>
/// <item>There is exactly one <c>@</c>, with a non-empty part on each side, and the domain contains a dot.</item>
/// <item>No white space or control characters, and at most <see cref="MaximumLength"/> characters.</item>
/// </list>
/// </summary>
public static class EmailAddressRules
{
    /// <summary>The longest address allowed by RFC 5321.</summary>
    public const int MaximumLength = 254;

    public static bool TryNormalise(string? input, out string address)
    {
        address = string.Empty;
        if (input is null)
        {
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed.Length is 0 or > MaximumLength)
        {
            return false;
        }

        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        var at = trimmed.IndexOf('@');
        if (at <= 0 || at != trimmed.LastIndexOf('@') || at == trimmed.Length - 1)
        {
            return false;
        }

        var domain = trimmed[(at + 1)..];
        if (domain.StartsWith('.') || domain.EndsWith('.') || !domain.Contains('.') || domain.Contains(".."))
        {
            return false;
        }

        address = trimmed;
        return true;
    }
}
