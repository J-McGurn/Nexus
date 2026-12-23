using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Text from a provider is untrusted, and may hold HTML. It is stored as plain text: the tags are removed here, and
/// the client only ever shows it as text.
/// </summary>
internal static partial class ProviderText
{
    public static string? Lines(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Contains('<')
            ? Tags().Replace(Breaks().Replace(Hidden().Replace(value, string.Empty), "\n"), string.Empty)
            : value;
        return Clean(WebUtility.HtmlDecode(text), maxLength, keepLineBreaks: true);
    }

    public static string? Line(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Clean(value, maxLength, keepLineBreaks: false);

    private static string? Clean(string value, int maxLength, bool keepLineBreaks)
    {
        var kept = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length && kept.Length < maxLength; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]) && kept.Length + 2 <= maxLength)
                {
                    kept.Append(c).Append(value[++i]);
                }
            }
            else if (!char.IsSurrogate(c) && (!char.IsControl(c) || (keepLineBreaks && c is '\n' or '\t')))
            {
                kept.Append(c);
            }
            else if (!keepLineBreaks && c is '\n' or '\t')
            {
                kept.Append(' ');
            }
        }

        var text = kept.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    [GeneratedRegex("<(script|style)\\b[^>]*>.*?</\\1\\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 1000)]
    private static partial Regex Hidden();

    [GeneratedRegex("<(br\\s*/?|/p|/div|/li|/h[1-6])\\s*>", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex Breaks();

    [GeneratedRegex("</?[a-zA-Z!][^>]*>", RegexOptions.None, 1000)]
    private static partial Regex Tags();
}
