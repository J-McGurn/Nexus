using Nexus.Domain.Calendars;

namespace Nexus.Application.Calendars;

/// <summary>
/// Works out the days of a series. It deals in dates only: the time of day and the time zone of an occurrence are
/// those of the series, applied by the domain, so that a series and a single event read the clocks the same way.
/// </summary>
public interface IRecurrenceExpander
{
    /// <summary>
    /// The days, in order, of a series that starts on <paramref name="start"/>, through <paramref name="last"/> and no
    /// later than the rule's own end.
    /// </summary>
    /// <param name="from">Days before this one are left out.</param>
    IEnumerable<DateOnly> Days(RecurrenceRule rule, DateOnly start, DateOnly last, DateOnly? from = null);

    /// <summary>
    /// The days, from the start through <paramref name="last"/>, of a rule written by a provider, which may use any
    /// part of RFC 5545 that falls on dates. Its <c>UNTIL</c> is left to the caller. The start is always among them,
    /// as RFC 5545 has it. Null when the rule cannot be expanded.
    /// </summary>
    IReadOnlyList<DateOnly>? ProviderDays(string rule, DateOnly start, DateOnly last);
}
