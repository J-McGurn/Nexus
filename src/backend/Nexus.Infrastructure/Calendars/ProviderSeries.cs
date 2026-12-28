using System.Globalization;
using Nexus.Application.Calendars;
using Nexus.Domain.Calendars;

namespace Nexus.Infrastructure.Calendars;

/// <summary>
/// The days of a mirrored series. Its rule is the provider's, which may use more of RFC 5545 than NEXUS writes: the
/// expander works out the dates, and the end, the excluded and the added dates are applied here, in the series' zone.
/// </summary>
internal static class ProviderSeries
{
    /// <summary>The days from <paramref name="from"/> through <paramref name="last"/>, or null when the rule cannot be expanded.</summary>
    public static IReadOnlyList<DateOnly>? Days(
        IRecurrenceExpander expander, CalendarEvent series, DateOnly from, DateOnly last)
    {
        var schedule = series.Schedule;
        var zone = schedule.IsAllDay ? null : TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId!);
        var until = Until(series.RecurrenceRule!, zone);
        var end = until is { } limit && limit.Day < last ? limit.Day : last;
        var days = expander.ProviderDays(series.RecurrenceRule!, schedule.FirstDay, end);
        if (days is null)
        {
            return null;
        }

        var all = new SortedSet<DateOnly>(days);
        foreach (var line in (series.RecurrenceExtra ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var excludes = line.StartsWith("EXDATE", StringComparison.OrdinalIgnoreCase);
            if (!excludes && !line.StartsWith("RDATE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var day in line[(colon + 1)..].Split(',').Select(value => Read(value, zone)?.Day).OfType<DateOnly>())
            {
                if (excludes)
                {
                    all.Remove(day);
                }
                else
                {
                    all.Add(day);
                }
            }
        }

        return [.. all.Where(day => day >= from && day <= last
            && (until?.Instant is not { } instant || schedule.On(day).StartUtc <= instant))];
    }

    /// <summary>The last moment a rule's <c>UNTIL</c> allows, or null when it has none.</summary>
    public static (DateOnly Day, DateTimeOffset? Instant)? Until(string rule, TimeZoneInfo? zone)
    {
        var part = rule.Split(';').FirstOrDefault(p => p.StartsWith("UNTIL=", StringComparison.OrdinalIgnoreCase));
        return part is null ? null : Read(part["UNTIL=".Length..], zone);
    }

    // 20270101, 20270101T090000 (a wall-clock time in the series' zone) or 20270101T090000Z.
    private static (DateOnly Day, DateTimeOffset? Instant)? Read(string value, TimeZoneInfo? zone)
    {
        value = value.Trim();
        if (value.Length < 8
            || !DateOnly.TryParseExact(value[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return null;
        }

        if (zone is not null && value.EndsWith('Z') && DateTimeOffset.TryParseExact(
            value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
        {
            return (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime), instant.ToUniversalTime());
        }

        return (day, null);
    }
}
