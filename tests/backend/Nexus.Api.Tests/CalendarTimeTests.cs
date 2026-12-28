using Nexus.Domain.Calendars;
using Nexus.Domain.Time;

namespace Nexus.Api.Tests;

/// <summary>Wall-clock times, time zones and daylight saving time. No database.</summary>
public sealed class CalendarTimeTests
{
    private static TimeZoneInfo Zone(string name)
    {
        Assert.True(TimeZones.TryFind(name, out var zone), $"The runtime has no zone {name}.");
        return zone;
    }

    private static DateTime Local(string value) => DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset Utc(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);

    [Theory]
    // Ordinary winter and summer times.
    [InlineData("Europe/London", "2026-12-23 10:00", "2026-12-23 10:00")]
    [InlineData("Europe/London", "2027-06-23 10:00", "2027-06-23 09:00")]
    [InlineData("America/New_York", "2027-01-15 09:00", "2027-01-15 14:00")]
    [InlineData("America/New_York", "2027-07-15 09:00", "2027-07-15 13:00")]
    // South of the equator, where summer time runs over the new year.
    [InlineData("Australia/Sydney", "2027-01-15 09:00", "2027-01-14 22:00")]
    [InlineData("Australia/Sydney", "2027-07-15 09:00", "2027-07-14 23:00")]
    [InlineData("Pacific/Auckland", "2027-01-15 09:00", "2027-01-14 20:00")]
    [InlineData("Pacific/Auckland", "2027-07-15 09:00", "2027-07-14 21:00")]
    // An offset of half an hour.
    [InlineData("Asia/Kolkata", "2026-12-23 10:00", "2026-12-23 04:30")]
    public void A_local_time_names_the_instant_that_its_zone_says(string zone, string local, string utc)
    {
        var resolved = ZonedTime.Resolve(Local(local), Zone(zone));

        Assert.Equal(Utc(utc), resolved.Utc);
        Assert.Equal(Local(local), resolved.Local);
        Assert.Equal(LocalTimeAdjustment.None, resolved.Adjustment);
    }

    [Theory]
    [InlineData("Europe/London", "2027-03-28 01:30", "2027-03-28 02:30", "2027-03-28 01:30")]
    [InlineData("America/New_York", "2027-03-14 02:30", "2027-03-14 03:30", "2027-03-14 07:30")]
    [InlineData("Australia/Sydney", "2027-10-03 02:30", "2027-10-03 03:30", "2027-10-02 16:30")]
    [InlineData("Pacific/Auckland", "2027-09-26 02:30", "2027-09-26 03:30", "2027-09-25 14:30")]
    public void A_time_the_clocks_skip_is_moved_on_by_the_gap(string zone, string local, string shifted, string utc)
    {
        var resolved = ZonedTime.Resolve(Local(local), Zone(zone));

        Assert.Equal(LocalTimeAdjustment.Skipped, resolved.Adjustment);
        Assert.Equal(Local(shifted), resolved.Local);
        Assert.Equal(Utc(utc), resolved.Utc);
    }

    [Theory]
    [InlineData("Europe/London", "2027-10-31 01:30", "2027-10-31 00:30")]
    [InlineData("America/New_York", "2027-11-07 01:30", "2027-11-07 05:30")]
    [InlineData("Australia/Sydney", "2027-04-04 02:30", "2027-04-03 15:30")]
    [InlineData("Pacific/Auckland", "2027-04-04 02:30", "2027-04-03 13:30")]
    public void A_time_that_happens_twice_takes_the_earlier_instant(string zone, string local, string utc)
    {
        var resolved = ZonedTime.Resolve(Local(local), Zone(zone));

        Assert.Equal(LocalTimeAdjustment.Repeated, resolved.Adjustment);
        Assert.Equal(Local(local), resolved.Local);
        Assert.Equal(Utc(utc), resolved.Utc);
    }

    [Fact]
    public void A_timed_event_must_end_after_it_starts_as_instants()
    {
        var london = Zone("Europe/London");

        Assert.Null(EventSchedule.Timed(Local("2026-12-23 10:00"), Local("2026-12-23 10:00"), london, out _));
        Assert.Null(EventSchedule.Timed(Local("2026-12-23 10:00"), Local("2026-12-23 09:00"), london, out _));
        // 01:30 does not exist and is moved to 02:30, after the end.
        Assert.Null(EventSchedule.Timed(Local("2027-03-28 01:30"), Local("2027-03-28 02:15"), london, out var adjustments));
        Assert.Contains(LocalTimeAdjustment.Skipped, adjustments);
    }

    [Fact]
    public void A_timed_event_can_cross_midnight_a_change_of_clocks_and_a_year()
    {
        var london = Zone("Europe/London");

        var overNewYear = EventSchedule.Timed(Local("2026-12-31 23:00"), Local("2027-01-01 01:00"), london, out _)!;
        Assert.Equal(TimeSpan.FromHours(2), overNewYear.EndUtc - overNewYear.StartUtc);

        // The clocks go forward at 01:00, so an event from 00:30 to 02:30 on the wall lasts one hour.
        var overTheChange = EventSchedule.Timed(Local("2027-03-28 00:30"), Local("2027-03-28 02:30"), london, out _)!;
        Assert.Equal(TimeSpan.FromHours(1), overTheChange.EndUtc - overTheChange.StartUtc);
        Assert.Equal("Europe/London", overTheChange.TimeZoneId);
    }

    [Fact]
    public void An_all_day_event_has_dates_with_an_exclusive_end_and_no_zone()
    {
        var day = new DateOnly(2027, 3, 28);
        var schedule = EventSchedule.AllDay(day, day.AddDays(1));

        Assert.True(schedule.IsAllDay);
        Assert.Equal((day, day.AddDays(1)), (schedule.StartDate, schedule.EndDate));
        Assert.Null(schedule.TimeZoneId);
        Assert.Null(schedule.StartUtc);
        Assert.Throws<ArgumentOutOfRangeException>(() => EventSchedule.AllDay(day, day));
        Assert.Throws<ArgumentOutOfRangeException>(() => EventSchedule.AllDay(new DateOnly(1999, 12, 31), new DateOnly(2000, 1, 2)));
        // The last day of the range is allowed, although the exclusive end is past it.
        Assert.NotNull(EventSchedule.AllDay(EventSchedule.DateMaximum, EventSchedule.DateMaximum.AddDays(1)));
    }

    [Fact]
    public void An_event_refuses_a_blank_or_overlong_title_and_overlong_text()
    {
        var schedule = EventSchedule.AllDay(new DateOnly(2026, 12, 23), new DateOnly(2026, 12, 24));
        CalendarEvent Create(string title, string? description = null, string? location = null) => CalendarEvent.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(), title, description, location, schedule, DateTimeOffset.UtcNow);

        Assert.Equal(EventOrigin.Nexus, Create(new string('a', 200)).Origin);
        Assert.Throws<ArgumentException>(() => Create(" "));
        Assert.Throws<ArgumentException>(() => Create(new string('a', 201)));
        Assert.Throws<ArgumentException>(() => Create("Title", description: new string('a', 4001)));
        Assert.Throws<ArgumentException>(() => Create("Title", location: new string('a', 301)));
    }
}
