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
