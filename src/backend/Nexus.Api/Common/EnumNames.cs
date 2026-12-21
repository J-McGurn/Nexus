namespace Nexus.Api.Common;

/// <summary>
/// The names that an enum has in the API: its member names in camel case. Parsing is strict: the exact name, never a
/// number and never another case.
/// </summary>
public static class EnumNames<T>
    where T : struct, Enum
{
    private static readonly IReadOnlyDictionary<T, string> Names =
        Enum.GetValues<T>().ToDictionary(value => value, value => CamelCase(value.ToString()));

    private static readonly IReadOnlyDictionary<string, T> Values =
        Names.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static string List { get; } = string.Join(", ", Names.Values);

    public static string Name(T value) => Names[value];

    public static bool TryParse(string name, out T value) => Values.TryGetValue(name, out value);

    private static string CamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
