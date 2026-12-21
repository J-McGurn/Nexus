using System.Globalization;
using Nexus.Application.Common;

namespace Nexus.Api.Common;

/// <summary>
/// Reads the strings of a query or body into values. They are read here, not bound by the framework, so that a bad
/// value is reported on its field like any other invalid input. An absent value gives the default.
/// </summary>
public static class QueryParsing
{
    public static T Enum<T>(ValidationErrors errors, string field, string label, string? value, T fallback)
        where T : struct, Enum
    {
        if (value is null)
        {
            return fallback;
        }

        if (EnumNames<T>.TryParse(value, out var parsed))
        {
            return parsed;
        }

        errors.Add(field, $"The {label} must be one of: {EnumNames<T>.List}.");
        return fallback;
    }

    public static SortDirection Direction(ValidationErrors errors, string? value, SortDirection fallback)
    {
        switch (value)
        {
            case null:
                return fallback;
            case "asc":
                return SortDirection.Ascending;
            case "desc":
                return SortDirection.Descending;
            default:
                errors.Add("direction", "The direction must be one of: asc, desc.");
                return fallback;
        }
    }

    public static PageRequest Page(ValidationErrors errors, string? page, string? pageSize) =>
        new(
            Number(errors, "page", "page", page, 1),
            Number(errors, "pageSize", "page size", pageSize, PageRequest.DefaultPageSize));

    /// <summary>A real calendar date written as <c>YYYY-MM-DD</c>, or null when none is given.</summary>
    public static DateOnly? Date(ValidationErrors errors, string field, string label, string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors.Add(field, $"The {label} must be a real date written as YYYY-MM-DD.");
        return null;
    }

    private static int Number(ValidationErrors errors, string field, string label, string? value, int fallback)
    {
        if (value is null)
        {
            return fallback;
        }

        if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        errors.Add(field, $"The {label} must be a whole number.");
        return fallback;
    }
}
