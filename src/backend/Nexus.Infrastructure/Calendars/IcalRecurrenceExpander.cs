using Ical.Net.DataTypes;
using Nexus.Application.Calendars;
using Nexus.Domain.Calendars;
using IcalEvent = Ical.Net.CalendarComponents.CalendarEvent;
using RecurrenceRule = Nexus.Domain.Calendars.RecurrenceRule;

namespace Nexus.Infrastructure.Calendars;

/// <summary>
/// Expands a rule with Ical.Net, the RFC 5545 library. Only calendar arithmetic is asked of it: the dates have no time
/// and no zone, and the end of the rule is applied here.
/// </summary>
public sealed class IcalRecurrenceExpander : IRecurrenceExpander
{
    public IEnumerable<DateOnly> Days(RecurrenceRule rule, DateOnly start, DateOnly last, DateOnly? from = null)
    {
        var end = rule.Until is { } until && until < last ? until : last;
        if (end < start)
        {
            yield break;
        }

        var near = Near(rule, start, from ?? start);
        var first = new CalDateTime(near.Year, near.Month, near.Day);
        var series = new IcalEvent { Start = first, RecurrenceRule = new RecurrencePattern(rule.Pattern(start)) };
        foreach (var occurrence in series.GetOccurrences(first))
        {
            var day = DateOnly.FromDateTime(occurrence.Period.StartTime.Value);
            if (day > end)
            {
                yield break;
            }

            if (from is null || day >= from)
            {
                yield return day;
            }
        }
    }

    private const int ProviderDaysMax = 20_000;

    public IReadOnlyList<DateOnly>? ProviderDays(string rule, DateOnly start, DateOnly last)
    {
        var parts = rule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("UNTIL=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        // Rules that repeat within a day are not dates, and are not expanded.
        if (parts.Any(part => part.Equals("FREQ=SECONDLY", StringComparison.OrdinalIgnoreCase)
            || part.Equals("FREQ=MINUTELY", StringComparison.OrdinalIgnoreCase)
            || part.Equals("FREQ=HOURLY", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("BYHOUR=", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("BYMINUTE=", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("BYSECOND=", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var days = new List<DateOnly>();
        if (last < start)
        {
            return days;
        }

        days.Add(start);
        try
        {
            var first = new CalDateTime(start.Year, start.Month, start.Day);
            var series = new IcalEvent { Start = first, RecurrenceRule = new RecurrencePattern(string.Join(';', parts)) };
            foreach (var occurrence in series.GetOccurrences(first))
            {
                var day = DateOnly.FromDateTime(occurrence.Period.StartTime.Value);
                if (day > last || days.Count >= ProviderDaysMax)
                {
                    break;
                }

                if (day != start)
                {
                    days.Add(day);
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The library refuses what it does not understand in more than one way.
            return null;
        }

        return days;
    }

    // A daily or weekly series that began long ago has the same days if it is counted from a later day that is a whole
    // number of intervals on, so it is not walked through from the start. Months and years are few enough to walk.
    private static DateOnly Near(RecurrenceRule rule, DateOnly start, DateOnly from)
    {
        var step = rule.Frequency switch
        {
            RecurrenceFrequency.Daily => rule.Interval,
            RecurrenceFrequency.Weekly => rule.Interval * 7,
            _ => 0,
        };
        return step == 0 || from <= start ? start : start.AddDays((from.DayNumber - start.DayNumber) / step * step);
    }
}
