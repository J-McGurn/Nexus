using System.Globalization;

namespace Nexus.Application.Common;

/// <summary>
/// The rules for text that a user types. Surrounding white space is removed and nothing else is altered. Lengths are
/// <see cref="string.Length"/> (UTF-16 code units). Messages name the rule and never repeat the input.
/// </summary>
public static class TextRules
{
    public const int SearchMaxLength = 100;

    public static string Normalise(string? value) => value?.Trim() ?? string.Empty;

    public static string? NormaliseOptional(string? value)
    {
        var normalised = Normalise(value);
        return normalised.Length == 0 ? null : normalised;
    }

    /// <summary>A required single line of text. <paramref name="label"/> is the field's name in a sentence.</summary>
    public static void RequireText(ValidationErrors errors, string field, string label, string value, int maxLength)
    {
        if (value.Length == 0)
        {
            errors.Add(field, $"Enter a {label}.");
            return;
        }

        CheckOptionalText(errors, field, label, value, maxLength, allowLineBreaks: false);
    }

    public static void CheckOptionalText(
        ValidationErrors errors, string field, string label, string? value, int maxLength, bool allowLineBreaks)
    {
        if (value is null)
        {
            return;
        }

        if (value.Length > maxLength)
        {
            errors.Add(field, $"The {label} must be at most {maxLength} characters.");
        }

        if (value.Any(c => char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')))
        {
            errors.Add(field, $"The {label} must not contain control characters.");
        }

        if (HasUnpairedSurrogate(value))
        {
            errors.Add(field, $"The {label} contains a character that is not valid.");
        }
    }

    /// <summary>The search text, trimmed. Null means that there is no search.</summary>
    public static string? CheckSearch(ValidationErrors errors, string? value)
    {
        var search = NormaliseOptional(value);
        CheckOptionalText(errors, "q", "search text", search, SearchMaxLength, allowLineBreaks: false);
        return search;
    }

    /// <summary>The version that an update must carry: the decimal number that a response gave.</summary>
    public static uint RequireVersion(ValidationErrors errors, string? value)
    {
        if (uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            return version;
        }

        errors.Add("version", "The version is missing or not valid.");
        return 0;
    }

    private static bool HasUnpairedSurrogate(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return true;
            }
        }

        return false;
    }
}
