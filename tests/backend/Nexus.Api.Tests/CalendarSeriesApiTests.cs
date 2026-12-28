using System.Net;
using System.Text.Json;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Repeating events: expansion, and changing and deleting one occurrence, the following ones or all.</summary>
public sealed class CalendarSeriesApiTests : IAsyncDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    // Mondays in January and February 2027.
    private const string First = "2027-01-04T09:00";
    private const string Second = "2027-01-11T09:00";
    private const string Third = "2027-01-18T09:00";
    private const string Fourth = "2027-01-25T09:00";

    private static object Weekly(int count = 6) => new { frequency = "weekly", weekdays = new[] { "mo" }, ends = "after", count };

    private static object Body(
        string title, string start, string end, object? recurrence, string? version = null, string? location = null) => new
        {
            title,
            location,
            startLocal = start,
            endLocal = end,
            timeZoneId = "Europe/London",
            recurrence,
            version,
        };

    private async Task<(TestClient Client, Guid Calendar, EventDto Series)> SeriesAsync(object? recurrence = null)
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendar = await client.PersonalCalendarAsync();
        var series = await (await client.PostAsync(EventsPath, new
        {
            calendarId = calendar,
            title = "Stand-up",
            startLocal = First,
            endLocal = "2027-01-04T09:30",
            timeZoneId = "Europe/London",
            recurrence = recurrence ?? Weekly(),
        })).ReadAsync<EventDto>(HttpStatusCode.Created);
        return (client, calendar, series);
    }

    private static async Task<List<ItemDto>> OccurrencesAsync(
        TestClient client, string from = "2027-01-01T00:00:00Z", string to = "2027-04-01T00:00:00Z") =>
        (await client.ItemsAsync(from, to)).Items.Where(i => i.Kind == "event").OrderBy(i => i.StartUtc).ThenBy(i => i.StartDate).ToList();

    private static async Task<List<string>> SummaryAsync(TestClient client) =>
        [.. (await OccurrencesAsync(client)).Select(i => $"{i.StartUtc:MM-dd HH:mm} {i.Title}")];

    private static async Task<EventDto> OccurrenceAsync(TestClient client, Guid id, string start) =>
        await (await client.GetAsync($"{EventsPath}/{id}?occurrenceStart={start}")).ReadAsync<EventDto>();

    private static Task<HttpResponseMessage> PutAsync(
        TestClient client, Guid id, string scope, string occurrence, object body) =>
        client.PutAsync($"{EventsPath}/{id}?scope={scope}&occurrenceStart={occurrence}", body);

    private static Task<HttpResponseMessage> DeleteAsync(
        TestClient client, Guid id, string scope, string occurrence, string version) =>
        client.DeleteAsync($"{EventsPath}/{id}?version={version}&scope={scope}&occurrenceStart={occurrence}");

    private static async Task<long> RowsAsync(Guid calendar) =>
        (long)(await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarEvents" WHERE "CalendarId" = $1""", calendar))!;

    [Fact]
    public async Task A_series_is_one_row_and_its_occurrences_are_worked_out()
    {
        var (client, calendar, series) = await SeriesAsync();

        Assert.True(series.IsRecurring);
        Assert.Equal(First, series.OccurrenceStart);
        // Six Mondays from 4 January: the number has become the date of the last of them.
        Assert.Equal(new DateOnly(2027, 2, 8), series.Recurrence!.Until);
        Assert.Equal(("weekly", 1, "mo"), (series.Recurrence.Frequency, series.Recurrence.Interval, Assert.Single(series.Recurrence.Weekdays)));
        Assert.Equal(1L, await RowsAsync(calendar));

        var items = await OccurrencesAsync(client);

        Assert.Equal(
            [First, Second, Third, Fourth, "2027-02-01T09:00", "2027-02-08T09:00"],
            items.Select(i => i.OccurrenceStart));
        Assert.All(items, i => Assert.Equal((series.Id, true, false, series.Version), (i.Id, i.IsRecurring, i.IsException, i.Version)));
        Assert.Equal(new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero), items[1].StartUtc);
        // A range in the middle of the series holds only its own occurrences.
        Assert.Equal([Third], (await OccurrencesAsync(client, "2027-01-17T00:00:00Z", "2027-01-20T00:00:00Z")).Select(i => i.OccurrenceStart));
        Assert.Empty(await OccurrencesAsync(client, "2027-02-09T00:00:00Z", "2027-03-01T00:00:00Z"));
    }

    [Theory]
    [InlineData("daily", null, null, "2027-01-31", "2027-02-05", "01-31,02-01,02-02,02-03,02-04")]
    [InlineData("monthly", null, "dayOfMonth", "2027-01-31", "2027-05-01", "01-31,03-31")]
    [InlineData("monthly", null, "lastWeekday", "2027-01-29", "2027-04-01", "01-29,02-26,03-26")]
    [InlineData("monthly", null, "nthWeekday", "2027-01-14", "2027-04-01", "01-14,02-11,03-11")]
    [InlineData("weekly", "th,fr", null, "2027-01-28", "2027-02-10", "01-28,01-29,02-04,02-05")]
    public async Task All_day_series_fall_on_the_days_their_rule_gives(
        string frequency, string? weekdays, string? monthlyMode, string start, string until, string expected)
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendar = await client.PersonalCalendarAsync();
        var end = DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture).AddDays(1).ToString("yyyy-MM-dd");
        await (await client.PostAsync(EventsPath, new
        {
            calendarId = calendar,
            title = "Series",
            allDay = true,
            startDate = start,
            endDate = end,
            recurrence = new { frequency, weekdays = weekdays?.Split(','), monthlyMode },
        })).ReadAsync<EventDto>(HttpStatusCode.Created);

        var items = await OccurrencesAsync(client, $"{start}T00:00:00Z", $"{until}T00:00:00Z");

        Assert.Equal(expected.Split(','), items.Select(i => i.StartDate!.Value.ToString("MM-dd")));
        Assert.All(items, i => Assert.Equal(i.StartDate!.Value.AddDays(1), i.EndDate));
    }

    [Fact]
    public async Task A_series_without_end_is_found_years_later_at_the_same_time_of_day()
    {
        var (client, _, _) = await SeriesAsync(new { frequency = "daily" });

        var summer = await OccurrencesAsync(client, "2041-07-01T00:00:00Z", "2041-07-03T00:00:00Z");

        Assert.Equal(["2041-07-01T09:00", "2041-07-02T09:00"], summer.Select(i => i.OccurrenceStart));
        Assert.All(summer, i => Assert.Equal(8, i.StartUtc!.Value.Hour));
    }

    [Theory]
    [InlineData("""{"frequency":"hourly"}""", "recurrence.frequency")]
    [InlineData("""{"frequency":"daily","interval":100}""", "recurrence.interval")]
    [InlineData("""{"frequency":"weekly","weekdays":[]}""", "recurrence.weekdays")]
    [InlineData("""{"frequency":"weekly","weekdays":["monday"]}""", "recurrence.weekdays")]
    [InlineData("""{"frequency":"weekly","weekdays":["tu"]}""", "recurrence.weekdays")]
    [InlineData("""{"frequency":"monthly","monthlyMode":"lastWeekday"}""", "recurrence.monthlyMode")]
    [InlineData("""{"frequency":"daily","ends":"onDate"}""", "recurrence.until")]
    [InlineData("""{"frequency":"daily","ends":"onDate","until":"2027-01-03"}""", "recurrence.until")]
    [InlineData("""{"frequency":"daily","ends":"after","count":1000}""", "recurrence.count")]
    public async Task A_rule_that_is_not_allowed_is_reported_and_nothing_is_saved(string recurrence, string field)
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendar = await client.PersonalCalendarAsync();

        var response = await client.PostAsync(EventsPath, new
        {
            calendarId = calendar,
            title = "x",
            startLocal = First,
            endLocal = "2027-01-04T10:00",
            timeZoneId = "Europe/London",
            recurrence = JsonSerializer.Deserialize<JsonElement>(recurrence),
        });

        Assert.Contains(field, (await response.ErrorsAsync()).Keys);
        Assert.Equal(0L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task A_change_of_one_occurrence_leaves_the_others()
    {
        var (client, calendar, series) = await SeriesAsync();

        var changed = await (await PutAsync(client, series.Id, "occurrence", Second,
            Body("Moved stand-up", "2027-03-02T11:00", "2027-03-02T11:45", null, series.Version))).ReadAsync<EventDto>();

        Assert.Equal((series.Id, true, Second), (changed.Id, changed.IsException, changed.OccurrenceStart));
        Assert.NotEqual(series.Version, changed.Version);
        Assert.Equal(2L, await RowsAsync(calendar));
        // It has moved to another month, and is not at its old time.
        Assert.Equal(
            ["01-04 09:00 Stand-up", "01-18 09:00 Stand-up", "01-25 09:00 Stand-up", "02-01 09:00 Stand-up", "02-08 09:00 Stand-up", "03-02 11:00 Moved stand-up"],
            await SummaryAsync(client));
        var march = Assert.Single(await OccurrencesAsync(client, "2027-03-01T00:00:00Z", "2027-04-01T00:00:00Z"));
        Assert.Equal((series.Id, true, Second, changed.Version), (march.Id, march.IsException, march.OccurrenceStart, march.Version));
        var read = await OccurrenceAsync(client, series.Id, Second);
        Assert.Equal(("Moved stand-up", "2027-03-02T11:00", true), (read.Title, read.StartLocal, read.IsException));

        // The series' version covers its occurrences: the old one is now stale for any of them.
        var stale = await PutAsync(client, series.Id, "occurrence", Third,
            Body("x", Third, "2027-01-18T09:30", null, series.Version));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // A change to one occurrence cannot change the rule.
        var rule = await (await PutAsync(client, series.Id, "occurrence", Third,
            Body("x", Third, "2027-01-18T09:30", new { frequency = "daily" }, changed.Version))).ErrorsAsync();
        Assert.Equal(["recurrence"], rule.Keys);
    }

    [Fact]
    public async Task Deleting_one_occurrence_removes_exactly_that_one()
    {
        var (client, calendar, series) = await SeriesAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "occurrence", Second, series.Version)).StatusCode);

        Assert.Equal(
            [First, Third, Fourth, "2027-02-01T09:00", "2027-02-08T09:00"],
            (await OccurrencesAsync(client)).Select(i => i.OccurrenceStart));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{EventsPath}/{series.Id}?occurrenceStart={Second}")).StatusCode);
        var version = (await OccurrencesAsync(client))[0].Version;
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(client, series.Id, "occurrence", Second, version)).StatusCode);
        Assert.Equal(2L, await RowsAsync(calendar));
        // Deleting the series takes the cancelled row with it.
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "series", First, version)).StatusCode);
        Assert.Equal(0L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task This_and_following_splits_the_series_and_takes_later_changes_with_it()
    {
        var (client, calendar, series) = await SeriesAsync();
        // One change before the split and one after it.
        var version = (await (await PutAsync(client, series.Id, "occurrence", Second,
            Body("Early change", Second, "2027-01-11T09:30", null, series.Version))).ReadAsync<EventDto>()).Version;
        version = (await (await PutAsync(client, series.Id, "occurrence", Fourth,
            Body("Late change", Fourth, "2027-01-25T09:30", null, version))).ReadAsync<EventDto>()).Version;

        var later = await (await PutAsync(client, series.Id, "following", Third,
            Body("Sync", Third, "2027-01-18T09:30", new { frequency = "weekly", weekdays = new[] { "mo" }, ends = "onDate", until = "2027-02-08" }, version, "Room 4")))
            .ReadAsync<EventDto>();

        Assert.NotEqual(series.Id, later.Id);
        Assert.Equal(Third, later.OccurrenceStart);
        Assert.Equal(
            ["01-04 09:00 Stand-up", "01-11 09:00 Early change", "01-18 09:00 Sync", "01-25 09:00 Late change", "02-01 09:00 Sync", "02-08 09:00 Sync"],
            await SummaryAsync(client));
        var old = await (await client.GetAsync($"{EventsPath}/{series.Id}")).ReadAsync<EventDto>();
        Assert.Equal((new DateOnly(2027, 1, 17), "Stand-up"), (old.Recurrence!.Until, old.Title));
        // The changed occurrence had its own title, and follows the new series in the field it had not changed.
        var carried = await OccurrenceAsync(client, later.Id, Fourth);
        Assert.Equal(("Late change", "Room 4", true), (carried.Title, carried.Location, carried.IsException));
        Assert.Equal(4L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task This_and_following_from_the_first_occurrence_is_the_whole_series_and_from_the_last_is_refused()
    {
        var (client, calendar, series) = await SeriesAsync(Weekly(2));

        var last = await PutAsync(client, series.Id, "following", Second,
            Body("x", Second, "2027-01-11T09:30", Weekly(1), series.Version));
        var problem = await last.ReadAsync<JsonElement>(HttpStatusCode.BadRequest);
        Assert.Equal("series_has_no_later_occurrences", problem.GetProperty("code").GetString());

        var first = await (await PutAsync(client, series.Id, "following", First,
            Body("All of it", First, "2027-01-04T09:30", Weekly(2), series.Version))).ReadAsync<EventDto>();
        Assert.Equal(series.Id, first.Id);
        Assert.Equal(["01-04 09:00 All of it", "01-11 09:00 All of it"], await SummaryAsync(client));
        Assert.Equal(1L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task Deleting_this_and_following_ends_the_series_before_it()
    {
        var (client, calendar, series) = await SeriesAsync();
        var version = (await (await PutAsync(client, series.Id, "occurrence", Fourth,
            Body("Later change", Fourth, "2027-01-25T09:30", null, series.Version))).ReadAsync<EventDto>()).Version;

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "following", Third, version)).StatusCode);

        Assert.Equal([First, Second], (await OccurrencesAsync(client)).Select(i => i.OccurrenceStart));
        Assert.Equal(1L, await RowsAsync(calendar));
        // From the first occurrence it is the series that goes.
        var current = (await OccurrencesAsync(client))[0].Version;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "following", First, current)).StatusCode);
        Assert.Equal(0L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task A_change_of_all_occurrences_keeps_individual_changes_unless_the_time_changes()
    {
        var (client, calendar, series) = await SeriesAsync();
        var version = (await (await PutAsync(client, series.Id, "occurrence", Second,
            Body("Special", Second, "2027-01-11T09:30", null, series.Version))).ReadAsync<EventDto>()).Version;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "occurrence", Third, version)).StatusCode);
        version = (await OccurrencesAsync(client))[0].Version;
        var rule = new { frequency = "weekly", weekdays = new[] { "mo" }, ends = "onDate", until = "2027-02-08" };

        // Opened on the fourth occurrence: its date is not the series' date, and only what changed is applied.
        var renamed = await (await PutAsync(client, series.Id, "series", Fourth,
            Body("Daily sync", Fourth, "2027-01-25T10:00", rule, version, "Room 4"))).ReadAsync<EventDto>();

        Assert.Equal(
            ["01-04 09:00 Daily sync", "01-11 09:00 Special", "01-25 09:00 Daily sync", "02-01 09:00 Daily sync", "02-08 09:00 Daily sync"],
            await SummaryAsync(client));
        var special = await OccurrenceAsync(client, series.Id, Second);
        Assert.Equal(("Room 4", "2027-01-11T10:00"), (special.Location, special.EndLocal));

        // A new time of day resets the changed and deleted occurrences.
        await (await PutAsync(client, series.Id, "series", Fourth,
            Body("Daily sync", "2027-01-25T11:00", "2027-01-25T12:00", rule, renamed.Version, "Room 4"))).ReadAsync<EventDto>();

        Assert.Equal(
            ["01-04 11:00 Daily sync", "01-11 11:00 Daily sync", "01-18 11:00 Daily sync", "01-25 11:00 Daily sync", "02-01 11:00 Daily sync", "02-08 11:00 Daily sync"],
            await SummaryAsync(client));
        Assert.Equal(1L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task A_preview_lists_what_would_be_reset_and_saves_nothing()
    {
        var (client, calendar, series) = await SeriesAsync();
        var version = (await (await PutAsync(client, series.Id, "occurrence", Second,
            Body("Special", "2027-01-12T15:00", "2027-01-12T15:30", null, series.Version))).ReadAsync<EventDto>()).Version;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, series.Id, "occurrence", Third, version)).StatusCode);
        version = (await OccurrencesAsync(client))[0].Version;
        var before = await SummaryAsync(client);
        var rows = await RowsAsync(calendar);
        var rule = new { frequency = "weekly", weekdays = new[] { "mo" }, ends = "onDate", until = "2027-02-08" };
        async Task<List<ResetDto>> PreviewAsync(string scope, string occurrence, string start, string end, object? repeat) =>
            (await (await client.PutAsync(
                $"{EventsPath}/{series.Id}?scope={scope}&occurrenceStart={occurrence}&preview=true",
                Body("Stand-up", start, end, repeat, version))).ReadAsync<PreviewDto>()).Reset;

        // A new time of day resets the changed occurrence, and brings the deleted one back.
        var moved = await PreviewAsync("series", Fourth, "2027-01-25T10:00", "2027-01-25T10:30", rule);
        Assert.Equal([new ResetDto(Second, "Special", false), new ResetDto(Third, "Stand-up", true)], moved);
        // From the fourth occurrence on, neither is affected.
        Assert.Empty(await PreviewAsync("following", Fourth, "2027-01-25T10:00", "2027-01-25T10:30", rule));
        // A change of text resets nothing.
        Assert.Empty(await PreviewAsync("series", Fourth, Fourth, "2027-01-25T09:30", rule));
        // A rule that no longer has those days loses the change, and the deleted occurrence does not come back.
        var tuesdays = await PreviewAsync(
            "series", Fourth, "2027-01-26T09:00", "2027-01-26T09:30",
            new { frequency = "weekly", weekdays = new[] { "tu" }, ends = "onDate", until = "2027-02-09" });
        Assert.Equal([new ResetDto(Second, "Special", false)], tuesdays);
        // Not repeating at all loses the change too.
        Assert.Equal([new ResetDto(Second, "Special", false)], await PreviewAsync("series", First, First, "2027-01-04T09:30", null));

        var drag = await (await client.PostAsync(
            $"{EventsPath}/{series.Id}/reschedule?scope=series&occurrenceStart={Fourth}&preview=true",
            new { startLocal = "2027-01-25T11:00", endLocal = "2027-01-25T11:30", timeZoneId = "Europe/London", version }))
            .ReadAsync<PreviewDto>();
        Assert.Equal(2, drag.Reset.Count);

        Assert.Equal(before, await SummaryAsync(client));
        Assert.Equal(rows, await RowsAsync(calendar));
        Assert.Equal(version, (await OccurrencesAsync(client))[0].Version);
    }

    [Fact]
    public async Task A_series_can_stop_repeating_and_an_event_can_start_to()
    {
        var (client, calendar, series) = await SeriesAsync();

        var single = await (await PutAsync(client, series.Id, "series", First,
            Body("Once", First, "2027-01-04T09:30", null, series.Version))).ReadAsync<EventDto>();

        Assert.False(single.IsRecurring);
        Assert.Equal(["01-04 09:00 Once"], await SummaryAsync(client));

        var again = await (await client.PutAsync($"{EventsPath}/{series.Id}",
            Body("Daily", First, "2027-01-04T09:30", new { frequency = "daily", ends = "after", count = 3 }, single.Version)))
            .ReadAsync<EventDto>();

        Assert.True(again.IsRecurring);
        Assert.Equal(["01-04 09:00 Daily", "01-05 09:00 Daily", "01-06 09:00 Daily"], await SummaryAsync(client));
        Assert.Equal(1L, await RowsAsync(calendar));
    }

    [Fact]
    public async Task A_move_applies_to_one_occurrence_the_following_or_all()
    {
        var (client, _, series) = await SeriesAsync();
        async Task<EventDto> MoveAsync(Guid id, string scope, string occurrence, string start, string end, string version) =>
            await (await client.PostAsync($"{EventsPath}/{id}/reschedule?scope={scope}&occurrenceStart={occurrence}", new
            {
                startLocal = start,
                endLocal = end,
                timeZoneId = "Europe/London",
                version,
            })).ReadAsync<EventDto>();

        var one = await MoveAsync(series.Id, "occurrence", First, "2027-01-05T15:00", "2027-01-05T15:30", series.Version);
        Assert.Equal("01-05 15:00 Stand-up", (await SummaryAsync(client))[0]);

        // All of them, a day later: the day of the week moves, and so does the end, keeping six occurrences.
        var all = await MoveAsync(series.Id, "series", Third, "2027-01-19T09:00", "2027-01-19T09:30", one.Version);
        Assert.Equal("2027-01-19T09:00", all.OccurrenceStart);
        Assert.Equal(["tu"], all.Recurrence!.Weekdays);
        Assert.Equal(new DateOnly(2027, 2, 9), all.Recurrence.Until);
        Assert.Equal(
            ["01-05 09:00", "01-12 09:00", "01-19 09:00", "01-26 09:00", "02-02 09:00", "02-09 09:00"],
            (await SummaryAsync(client)).Select(line => line[..11]));

        var following = await MoveAsync(series.Id, "following", "2027-01-26T09:00", "2027-01-26T14:00", "2027-01-26T15:00", all.Version);
        Assert.NotEqual(series.Id, following.Id);
        Assert.Equal(
            ["01-05 09:00", "01-12 09:00", "01-19 09:00", "01-26 14:00", "02-02 14:00", "02-09 14:00"],
            (await SummaryAsync(client)).Select(line => line[..11]));
    }

    [Fact]
    public async Task Moving_one_day_of_a_rule_on_two_days_keeps_the_first_week()
    {
        var (client, _, series) = await SeriesAsync(new { frequency = "weekly", weekdays = new[] { "mo", "we" }, ends = "onDate", until = "2027-01-15" });

        // The Wednesday is opened and moved to Thursday, for all occurrences.
        var changed = await (await PutAsync(client, series.Id, "series", "2027-01-06T09:00", Body(
            "Stand-up", "2027-01-07T09:00", "2027-01-07T09:30",
            new { frequency = "weekly", weekdays = new[] { "mo", "th" }, ends = "onDate", until = "2027-01-15" }, series.Version)))
            .ReadAsync<EventDto>();

        Assert.Equal("2027-01-07T09:00", changed.OccurrenceStart);
        Assert.Equal(
            [First, "2027-01-07T09:00", Second, "2027-01-14T09:00"],
            (await OccurrencesAsync(client)).Select(i => i.OccurrenceStart));
    }

    [Fact]
    public async Task A_change_to_a_series_names_a_scope_and_a_real_occurrence()
    {
        var (client, _, series) = await SeriesAsync();
        var path = $"{EventsPath}/{series.Id}";
        var body = Body("x", First, "2027-01-04T09:30", Weekly(), series.Version);

        Assert.Equal(["scope"], (await (await client.PutAsync(path, body)).ErrorsAsync()).Keys);
        Assert.Equal(["scope"], (await (await client.PutAsync($"{path}?scope=some", body)).ErrorsAsync()).Keys);
        Assert.Equal(["occurrenceStart"], (await (await client.PutAsync($"{path}?scope=following", body)).ErrorsAsync()).Keys);
        Assert.Equal(["scope"], (await (await client.DeleteAsync($"{path}?version={series.Version}")).ErrorsAsync()).Keys);
        foreach (var notThere in new[] { "2027-01-05T09:00", "2027-01-11T10:00", "2027-03-01T09:00", "2026-12-28T09:00" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{path}?occurrenceStart={notThere}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(client, series.Id, "occurrence", notThere, body)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(client, series.Id, "occurrence", notThere, series.Version)).StatusCode);
        }

        Assert.Equal(6, (await OccurrencesAsync(client)).Count);
    }

    [Fact]
    public async Task A_month_of_many_long_running_series_is_cut_at_the_limit_and_read_quickly()
    {
        var (client, id) = await _factory.NewUserAsync();
        var calendar = await client.PersonalCalendarAsync();
        await Sql.ExecuteAsync(
            """
            INSERT INTO "CalendarEvents" ("Id", "OwnerId", "CalendarId", "Origin", "Title", "IsAllDay", "StartLocal", "EndLocal", "TimeZoneId", "StartUtc", "EndUtc", "RecurrenceRule", "CreatedUtc", "UpdatedUtc")
            SELECT gen_random_uuid(), $1, $2, 'Nexus', 'Series ' || n, false, timestamp '2020-01-01 09:00', timestamp '2020-01-01 09:30', 'Europe/London', timestamptz '2020-01-01 09:00Z', timestamptz '2020-01-01 09:30Z', 'FREQ=DAILY', now(), now()
            FROM generate_series(1, 100) n
            """,
            id, calendar);
        await client.ItemsAsync("2027-01-01T00:00:00Z", "2027-01-02T00:00:00Z");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var range = await client.ItemsAsync("2027-06-01T00:00:00Z", "2027-07-13T00:00:00Z");
        clock.Stop();

        TestContext.Current.TestOutputHelper?.WriteLine($"Six weeks of 100 daily series since 2020: {clock.ElapsedMilliseconds} ms.");
        Assert.True(range.Truncated);
        Assert.Equal(2000, range.Items.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"The range read took {clock.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task Another_users_series_cannot_be_read_changed_or_deleted()
    {
        var (owner, calendar, series) = await SeriesAsync();
        var (other, _) = await _factory.NewUserAsync();

        var answers = new[]
        {
            await other.GetAsync($"{EventsPath}/{series.Id}?occurrenceStart={First}"),
            await PutAsync(other, series.Id, "occurrence", Second, Body("x", Second, "2027-01-11T09:30", null, series.Version)),
            await PutAsync(other, series.Id, "series", First, Body("x", First, "2027-01-04T09:30", Weekly(), series.Version)),
            await other.PostAsync($"{EventsPath}/{series.Id}/reschedule?scope=following&occurrenceStart={Third}", new
            {
                startLocal = Third,
                endLocal = "2027-01-18T10:00",
                timeZoneId = "Europe/London",
                version = series.Version,
            }),
            await DeleteAsync(other, series.Id, "occurrence", Second, series.Version),
            await DeleteAsync(other, series.Id, "series", First, series.Version),
        };

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode));
        Assert.Empty(await OccurrencesAsync(other));
        Assert.Equal(6, (await OccurrencesAsync(owner)).Count);
        Assert.Equal(1L, await RowsAsync(calendar));
    }
}
