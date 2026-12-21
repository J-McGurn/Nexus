namespace Nexus.Infrastructure.Persistence;

/// <summary>Builds <c>LIKE</c> patterns in which the text that a user typed has no wildcards.</summary>
public static class LikePattern
{
    public const string Escape = "\\";

    /// <summary>A pattern that matches any value containing <paramref name="text"/> exactly as written.</summary>
    public static string Contains(string text) =>
        "%" + text
            .Replace(Escape, Escape + Escape, StringComparison.Ordinal)
            .Replace("%", Escape + "%", StringComparison.Ordinal)
            .Replace("_", Escape + "_", StringComparison.Ordinal)
        + "%";
}
