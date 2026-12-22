using Nexus.Domain.Tasks;

namespace Nexus.Application.Projects;

/// <summary>
/// Suggests a key prefix from a project's name: the first letters of its first word, then its initials, then the
/// first with a number. The migration that gave existing projects a prefix follows the same first rule.
/// </summary>
public static class KeyPrefixSuggestion
{
    private const string Fallback = "PRJ";

    /// <summary>Prefixes to try, best first. The list is long enough that one of them is free.</summary>
    public static IEnumerable<string> Candidates(string? name)
    {
        var words = (name ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string([.. word.Where(char.IsAsciiLetter)]).ToUpperInvariant())
            .ToList();

        var first = words.Count > 0 ? words[0] : string.Empty;
        var stem = first.Length >= TaskKeySpace.PrefixMinLength ? first[..Math.Min(3, first.Length)] : Fallback;
        yield return stem;

        var initials = new string([.. words.Where(word => word.Length > 0).Take(4).Select(word => word[0])]);
        if (initials.Length >= TaskKeySpace.PrefixMinLength && initials != stem)
        {
            yield return initials;
        }

        for (var number = 2; number < 10_000; number++)
        {
            yield return $"{stem}{number}";
        }
    }
}
