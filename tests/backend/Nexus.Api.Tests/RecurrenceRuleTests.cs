using System.Globalization;
using System.Text.Json;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Calendars;

namespace Nexus.Api.Tests;

/// <summary>
/// Repeat rules and their expansion. The cases are a file that the frontend's tests read too, so that the dates the
/// editor previews are the dates the server produces. No database.
/// </summary>
public sealed class RecurrenceRuleTests
{
    private sealed record Rule(string Frequency, int? Interval, string[]? Weekdays, string? MonthlyMode, string? Until);

    private sealed record Case(string Name, Rule Rule, string Start, string Through, string[] Days);

    private static DateOnly Day(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static List<Case> Cases()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        var file = Path.Combine(directory!.FullName, "tests", "fixtures", "recurrence-cases.json");
        return JsonSerializer.Deserialize<List<Case>>(File.ReadAllText(file), JsonSerializerOptions.Web)!;
    }

    private static RecurrenceRule Build(Rule rule)
    {
        string[] names = ["su", "mo", "tu", "we", "th", "fr", "sa"];
        return RecurrenceRule.Create(
            Enum.Parse<RecurrenceFrequency>(rule.Frequency, ignoreCase: true),
            rule.Interval ?? 1,
            rule.Weekdays?.Select(name => (DayOfWeek)Array.IndexOf(names, name)),
            rule.MonthlyMode is null ? null : Enum.Parse<MonthlyMode>(rule.MonthlyMode, ignoreCase: true),
            rule.Until is null ? null : Day(rule.Until));
    }

    public static TheoryData<string> CaseNames() => [.. Cases().Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_library_gives_the_days_of_the_shared_cases(string name)
    {
        var shared = Cases().Single(c => c.Name == name);
        var rule = Build(shared.Rule);

        var days = new IcalRecurrenceExpander().Days(rule, Day(shared.Start), Day(shared.Through));

        Assert.Equal(shared.Days.Select(Day), days);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Starting_to_look_later_gives_the_same_days_as_walking_from_the_start(int interval)
    {
        var expander = new IcalRecurrenceExpander();
        var start = new DateOnly(2020, 1, 1);
        var (from, last) = (new DateOnly(2027, 6, 1), new DateOnly(2027, 7, 15));
        RecurrenceRule[] rules =
        [
            RecurrenceRule.Create(RecurrenceFrequency.Daily, interval),
            // Wednesday is the start. Monday and Sunday fall on either side of it in the same week.
            RecurrenceRule.Create(RecurrenceFrequency.Weekly, interval, [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Sunday]),
        ];

        foreach (var rule in rules)
        {
            var walked = expander.Days(rule, start, last).Where(day => day >= from).ToList();

            Assert.NotEmpty(walked);
            Assert.Equal(walked, expander.Days(rule, start, last, from));
        }
    }

    [Theory]
    [InlineData("Europe/London")]
    [InlineData("America/New_York")]
    [InlineData("Australia/Sydney")]
    [InlineData("Pacific/Auckland")]
    public void A_weekly_series_stays_at_its_time_of_day_through_both_changes_of_clocks(string name)
    {
        Assert.True(TimeZones.TryFind(name, out var zone));
        var series = EventSchedule.Timed(
            new DateTime(2027, 1, 4, 9, 0, 0), new DateTime(2027, 1, 4, 10, 0, 0), zone, out _, keepWallClock: true)!;
        var rule = RecurrenceRule.Create(RecurrenceFrequency.Weekly, weekdays: [DayOfWeek.Monday]);

        var occurrences = new IcalRecurrenceExpander()
            .Days(rule, series.FirstDay, new DateOnly(2027, 12, 31))
            .Select(series.On)
            .ToList();

        Assert.Equal(52, occurrences.Count);
        Assert.All(occurrences, o => Assert.Equal((9, 10), (o.StartLocal!.Value.Hour, o.EndLocal!.Value.Hour)));
        Assert.All(occurrences, o => Assert.Equal(TimeSpan.FromHours(1), o.EndUtc - o.StartUtc));
        // Summer and winter give two different instants for the same time of day.
        Assert.Equal(2, occurrences.Select(o => o.StartUtc!.Value.TimeOfDay).Distinct().Count());
    }

    [Fact]
    public void An_occurrence_at_a_time_the_clocks_skip_is_moved_on_and_keeps_its_key()
    {
        Assert.True(TimeZones.TryFind("Europe/London", out var london));
        // The series starts on the day the clocks go forward, at a time that does not exist that day.
        var series = EventSchedule.Timed(
            new DateTime(2027, 3, 28, 1, 30, 0), new DateTime(2027, 3, 28, 2, 45, 0), london, out var adjustments,
            keepWallClock: true)!;
        Assert.Contains(LocalTimeAdjustment.Skipped, adjustments);

        var first = series.On(new DateOnly(2027, 3, 28));
        var next = series.On(new DateOnly(2027, 3, 29));

        Assert.Equal(new DateTime(2027, 3, 28, 2, 30, 0), first.StartLocal);
        Assert.Equal(new DateTime(2027, 3, 28, 1, 30, 0), series.OccurrenceKey(new DateOnly(2027, 3, 28)));
        // The next day is at the series' own time again.
        Assert.Equal(new DateTime(2027, 3, 29, 1, 30, 0), next.StartLocal);
    }

    [Fact]
    public void An_all_day_series_keeps_its_length_and_has_no_zone()
    {
        var series = EventSchedule.AllDay(new DateOnly(2027, 3, 27), new DateOnly(2027, 3, 29));

        var later = series.On(new DateOnly(2027, 10, 30));

        Assert.Equal((new DateOnly(2027, 10, 30), new DateOnly(2027, 11, 1)), (later.StartDate, later.EndDate));
        Assert.Null(later.TimeZoneId);
    }

    [Theory]
    [InlineData("daily", "2027-06-15", "FREQ=DAILY")]
    [InlineData("weekly", "2027-06-15", "FREQ=WEEKLY;BYDAY=TU,TH")]
    [InlineData("dayOfMonth", "2027-06-15", "FREQ=MONTHLY;BYMONTHDAY=15")]
    [InlineData("nthWeekday", "2027-06-15", "FREQ=MONTHLY;BYDAY=3TU")]
    [InlineData("lastWeekday", "2027-06-29", "FREQ=MONTHLY;BYDAY=-1TU")]
    [InlineData("yearly", "2027-06-15", "FREQ=YEARLY")]
    public void A_rule_is_written_as_rfc_5545_and_read_back(string kind, string start, string expected)
    {
        var rule = kind switch
        {
            "daily" => RecurrenceRule.Create(RecurrenceFrequency.Daily),
            "weekly" => RecurrenceRule.Create(RecurrenceFrequency.Weekly, weekdays: [DayOfWeek.Thursday, DayOfWeek.Tuesday]),
            "yearly" => RecurrenceRule.Create(RecurrenceFrequency.Yearly),
            _ => RecurrenceRule.Create(RecurrenceFrequency.Monthly, monthly: Enum.Parse<MonthlyMode>(kind, ignoreCase: true)),
        };

        var text = rule.ToText(Day(start), zone: null);

        Assert.Equal(expected, text);
        Assert.True(RecurrenceRule.TryParse(text, null, out var read));
        Assert.Equal(text, read.ToText(Day(start), null));
    }

    [Fact]
    public void An_end_is_the_end_of_its_day_in_the_series_zone_written_in_utc()
    {
        Assert.True(TimeZones.TryFind("America/New_York", out var zone));
        var rule = RecurrenceRule.Create(RecurrenceFrequency.Daily, interval: 3, until: new DateOnly(2027, 3, 31));

        var timed = rule.ToText(new DateOnly(2027, 3, 1), zone);
        var allDay = rule.ToText(new DateOnly(2027, 3, 1), null);

        Assert.Equal("FREQ=DAILY;INTERVAL=3;UNTIL=20270401T035959Z", timed);
        Assert.Equal("FREQ=DAILY;INTERVAL=3;UNTIL=20270331", allDay);
        Assert.True(RecurrenceRule.TryParse(timed, zone, out var read));
        Assert.Equal(new DateOnly(2027, 3, 31), read.Until);
    }

    [Theory]
    [InlineData("FREQ=HOURLY")]
    [InlineData("FREQ=DAILY;COUNT=3")]
    [InlineData("FREQ=MONTHLY;BYDAY=MO;BYSETPOS=-1")]
    [InlineData("FREQ=MONTHLY;BYDAY=5FR")]
    [InlineData("FREQ=WEEKLY")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO;WKST=SU")]
    [InlineData("FREQ=DAILY;INTERVAL=100")]
    [InlineData("nonsense")]
    public void A_rule_outside_what_nexus_writes_is_not_read(string text)
    {
        Assert.False(RecurrenceRule.TryParse(text, null, out _));
    }

    [Theory]
    // From a Friday to the Thursday before, and to the Monday after.
    [InlineData("2027-01-15", "2027-01-14", "FREQ=WEEKLY;BYDAY=TH", "FREQ=MONTHLY;BYDAY=2TH")]
    [InlineData("2027-01-15", "2027-01-18", "FREQ=WEEKLY;BYDAY=MO", "FREQ=MONTHLY;BYDAY=3MO")]
    // To the 29th, which is no fifth Friday of every month but is the last one of January.
    [InlineData("2027-01-15", "2027-01-29", "FREQ=WEEKLY;BYDAY=FR", "FREQ=MONTHLY;BYDAY=-1FR")]
    public void A_moved_rule_moves_its_days_with_it(string from, string to, string weekly, string monthly)
    {
        var week = RecurrenceRule.Create(RecurrenceFrequency.Weekly, weekdays: [Day(from).DayOfWeek]);
        var month = RecurrenceRule.Create(RecurrenceFrequency.Monthly, monthly: MonthlyMode.NthWeekday);

        Assert.Equal(weekly, week.MovedBy(Day(from), Day(to)).Pattern(Day(to)));
        Assert.Equal(monthly, month.MovedBy(Day(from), Day(to)).Pattern(Day(to)));
    }
}
