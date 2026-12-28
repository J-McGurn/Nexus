using System.Globalization;

namespace Nexus.Domain.Calendars;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>Which day of each month a monthly series uses. All three are read from the date the series starts on.</summary>
public enum MonthlyMode
{
    /// <summary>The same day number. Months without it are skipped.</summary>
    DayOfMonth,

    /// <summary>The same weekday in the same week of the month, one to four, such as the second Thursday.</summary>
    NthWeekday,

    /// <summary>The last such weekday of the month.</summary>
    LastWeekday,
}

/// <summary>
/// The repeat rules that NEXUS creates and edits: the part of RFC 5545 that its editor offers. A rule ends on a date,
/// which is the last day, in the series' own zone, on which an occurrence may start, or it never ends. A number of
/// occurrences is turned into such a date when the series is saved, so that splitting a series needs no counting.
/// </summary>
public sealed record RecurrenceRule
{
    public const int IntervalMax = 99;
    public const int CountMax = 999;
    public const int TextMaxLength = 500;

    private static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    private RecurrenceRule(
        RecurrenceFrequency frequency, int interval, IReadOnlyList<DayOfWeek> weekdays, MonthlyMode? monthly, DateOnly? until)
    {
        Frequency = frequency;
        Interval = interval;
        Weekdays = weekdays;
        Monthly = monthly;
        Until = until;
    }

    public RecurrenceFrequency Frequency { get; }

    public int Interval { get; }

    /// <summary>The days of a weekly rule, Monday first. Empty for the others.</summary>
    public IReadOnlyList<DayOfWeek> Weekdays { get; }

    /// <summary>Set for a monthly rule only.</summary>
    public MonthlyMode? Monthly { get; }

    public DateOnly? Until { get; private init; }

    public static RecurrenceRule Create(
        RecurrenceFrequency frequency,
        int interval = 1,
        IEnumerable<DayOfWeek>? weekdays = null,
        MonthlyMode? monthly = null,
        DateOnly? until = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interval, IntervalMax);
        var days = frequency == RecurrenceFrequency.Weekly
            ? (weekdays ?? []).Distinct().OrderBy(MondayFirst).ToArray()
            : [];
        if (frequency == RecurrenceFrequency.Weekly && days.Length == 0)
        {
            throw new ArgumentException("A weekly rule needs at least one day.", nameof(weekdays));
        }

        return new RecurrenceRule(
            frequency, interval, days,
            frequency == RecurrenceFrequency.Monthly ? monthly ?? MonthlyMode.DayOfMonth : null, until);
    }

    public RecurrenceRule EndingOn(DateOnly? until) => this with { Until = until };

    /// <summary>
    /// Whether a series of this rule can start on <paramref name="start"/>, which is always its first occurrence.
    /// </summary>
    public bool CanStartOn(DateOnly start) => Frequency switch
    {
        RecurrenceFrequency.Weekly => Weekdays.Contains(start.DayOfWeek),
        RecurrenceFrequency.Monthly => Monthly switch
        {
            MonthlyMode.NthWeekday => start.Day <= 28,
            MonthlyMode.LastWeekday => IsLastOfItsWeekday(start),
            _ => true,
        },
        _ => true,
    };

    /// <summary>The first day on or after <paramref name="day"/> that a series of this rule can start on.</summary>
    public DateOnly FirstStartFrom(DateOnly day)
    {
        while (!CanStartOn(day))
        {
            day = day.AddDays(1);
        }

        return day;
    }

    /// <summary>
    /// The rule of a series whose occurrences are all moved by the difference between two dates: the days of a weekly
    /// rule move with them, and a monthly rule keeps to the kind of day it can.
    /// </summary>
    public RecurrenceRule MovedBy(DateOnly from, DateOnly to)
    {
        var shift = to.DayNumber - from.DayNumber;
        if (shift == 0)
        {
            return this;
        }

        var days = Weekdays.Select(day => (DayOfWeek)((((int)day + shift) % 7 + 7) % 7)).OrderBy(MondayFirst).ToArray();
        var monthly = Monthly switch
        {
            MonthlyMode.NthWeekday when to.Day > 28 => MonthlyMode.LastWeekday,
            MonthlyMode.LastWeekday when !IsLastOfItsWeekday(to) => MonthlyMode.NthWeekday,
            _ => Monthly,
        };
        return new RecurrenceRule(Frequency, Interval, days, monthly, Until);
    }

    /// <summary>The rule without its end, as RFC 5545 writes it for a series that starts on <paramref name="start"/>.</summary>
    public string Pattern(DateOnly start)
    {
        var parts = new List<string> { $"FREQ={Frequency.ToString().ToUpperInvariant()}" };
        if (Interval > 1)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"INTERVAL={Interval}"));
        }

        if (Frequency == RecurrenceFrequency.Weekly)
        {
            parts.Add($"BYDAY={string.Join(',', Weekdays.Select(day => DayCodes[(int)day]))}");
        }
        else if (Monthly == MonthlyMode.DayOfMonth)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"BYMONTHDAY={start.Day}"));
        }
        else if (Monthly is { } mode)
        {
            var ordinal = mode == MonthlyMode.LastWeekday ? -1 : (start.Day - 1) / 7 + 1;
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"BYDAY={ordinal}{DayCodes[(int)start.DayOfWeek]}"));
        }

        return string.Join(';', parts);
    }

    /// <summary>
    /// The <c>RRULE</c> value to store. Its <c>UNTIL</c> is a date for an all-day series, and otherwise the end of the
    /// last day in the series' zone, written in UTC.
    /// </summary>
    /// <param name="zone">The series' zone, or null for an all-day series.</param>
    public string ToText(DateOnly start, TimeZoneInfo? zone)
    {
        var pattern = Pattern(start);
        if (Until is not { } until)
        {
            return pattern;
        }

        var value = zone is null
            ? until.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : ZonedTime.Resolve(until.ToDateTime(new TimeOnly(23, 59, 59)), zone).Utc
                .ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return $"{pattern};UNTIL={value}";
    }

    /// <summary>Reads a stored rule. False for anything outside what NEXUS writes.</summary>
    public static bool TryParse(string text, TimeZoneInfo? zone, out RecurrenceRule rule)
    {
        rule = null!;
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in text.Split(';'))
        {
            var pair = part.Split('=');
            if (pair.Length != 2 || !parts.TryAdd(pair[0], pair[1]))
            {
                return false;
            }
        }

        if (!parts.Remove("FREQ", out var frequencyText)
            || !Enum.TryParse<RecurrenceFrequency>(frequencyText, ignoreCase: true, out var frequency))
        {
            return false;
        }

        var interval = 1;
        if (parts.Remove("INTERVAL", out var intervalText)
            && (!int.TryParse(intervalText, NumberStyles.None, CultureInfo.InvariantCulture, out interval)
                || interval is < 1 or > IntervalMax))
        {
            return false;
        }

        DateOnly? until = null;
        if (parts.Remove("UNTIL", out var untilText))
        {
            if (DateOnly.TryParseExact(untilText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                until = day;
            }
            else if (zone is not null && DateTimeOffset.TryParseExact(
                untilText, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
            {
                until = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
            }
            else
            {
                return false;
            }
        }

        var weekdays = new List<DayOfWeek>();
        MonthlyMode? monthly = null;
        if (parts.Remove("BYDAY", out var byDay))
        {
            if (frequency == RecurrenceFrequency.Weekly)
            {
                foreach (var code in byDay.Split(','))
                {
                    var day = Array.IndexOf(DayCodes, code);
                    if (day < 0)
                    {
                        return false;
                    }

                    weekdays.Add((DayOfWeek)day);
                }
            }
            else if (frequency == RecurrenceFrequency.Monthly && byDay.Length > 2
                && Array.IndexOf(DayCodes, byDay[^2..]) >= 0
                && int.TryParse(byDay[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ordinal)
                && ordinal is -1 or (>= 1 and <= 4))
            {
                monthly = ordinal < 0 ? MonthlyMode.LastWeekday : MonthlyMode.NthWeekday;
            }
            else
            {
                return false;
            }
        }

        if (parts.Remove("BYMONTHDAY", out _))
        {
            if (frequency != RecurrenceFrequency.Monthly || monthly is not null)
            {
                return false;
            }

            monthly = MonthlyMode.DayOfMonth;
        }

        if (parts.Count > 0 || (frequency == RecurrenceFrequency.Weekly && weekdays.Count == 0))
        {
            return false;
        }

        rule = Create(frequency, interval, weekdays, monthly, until);
        return true;
    }

    private static int MondayFirst(DayOfWeek day) => ((int)day + 6) % 7;

    private static bool IsLastOfItsWeekday(DateOnly day) => day.AddDays(7).Month != day.Month;
}
