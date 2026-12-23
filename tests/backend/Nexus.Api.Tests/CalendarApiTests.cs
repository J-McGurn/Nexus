using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

public sealed class CalendarApiTests : IAsyncDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static string Day(int fromToday) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(fromToday).ToString("yyyy-MM-dd");

    [Fact]
    public async Task The_three_calendars_are_created_on_first_read_and_only_once()
    {
        var (client, _) = await _factory.NewUserAsync();

        var first = await client.CalendarsAsync();
        var second = await client.CalendarsAsync();

        Assert.Equal(
            [("personal", "NEXUS Personal", "blue"), ("tasks", "NEXUS Tasks", "teal"), ("projects", "NEXUS Projects", "violet")],
            first.Select(c => (c.Kind, c.Name, c.ColourKey)));
        Assert.All(first, c => Assert.True(c.IsVisible));
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task First_reads_that_race_create_one_calendar_of_each_kind()
    {
        var (client, id) = await _factory.NewUserAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetAsync(CalendarsPath)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(3L, await Sql.ScalarAsync("""SELECT count(*) FROM "Calendars" WHERE "OwnerId" = $1""", id));
    }

    [Fact]
    public async Task Visibility_and_colour_are_saved_with_the_current_version_only()
    {
        var (client, _) = await _factory.NewUserAsync();
        var personal = (await client.CalendarsAsync())[0];
        var path = $"{CalendarsPath}/{personal.Id}";

        var changed = await (await client.PutAsync(path, new { isVisible = false, colourKey = "amber", sortOrder = 0, version = personal.Version }))
            .ReadAsync<CalendarDto>();

        Assert.False(changed.IsVisible);
        Assert.Equal("amber", changed.ColourKey);
        Assert.NotEqual(personal.Version, changed.Version);
        Assert.Equal(changed, (await client.CalendarsAsync())[0]);

        var stale = await client.PutAsync(path, new { isVisible = true, colourKey = "blue", sortOrder = 0, version = personal.Version });
        var problem = await stale.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
        Assert.Equal("concurrency_conflict", problem.GetProperty("code").GetString());

        var invalid = await (await client.PutAsync(path, new { colourKey = "#ff0000", sortOrder = -1 })).ErrorsAsync();
        Assert.Equal(["colourKey", "isVisible", "sortOrder", "version"], invalid.Keys.Order());
    }

    [Fact]
    public async Task An_event_is_created_read_changed_and_deleted()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendarId = await client.PersonalCalendarAsync();

        var response = await client.PostAsync(EventsPath, new
        {
            calendarId,
            title = "  Design review  ",
            description = "Line one\nLine two",
            location = "Room 4",
            startLocal = "2027-06-23T14:00",
            endLocal = "2027-06-23T15:00",
            timeZoneId = "Europe/London",
        });
        var created = await response.ReadAsync<EventDto>(HttpStatusCode.Created);

        Assert.Equal($"{EventsPath}/{created.Id}", response.Headers.Location?.ToString());
        Assert.Equal("Design review", created.Title);
        Assert.Equal("nexus", created.Origin);
        Assert.False(created.AllDay);
        Assert.Equal(("2027-06-23T14:00", "2027-06-23T15:00"), (created.StartLocal, created.EndLocal));
        Assert.Equal(new DateTimeOffset(2027, 6, 23, 13, 0, 0, TimeSpan.Zero), created.StartUtc);
        Assert.Empty(created.Warnings);

        var path = $"{EventsPath}/{created.Id}";
        Assert.Equal(created.Version, (await (await client.GetAsync(path)).ReadAsync<EventDto>()).Version);

        var changed = await (await client.PutAsync(path, new
        {
            title = "Design review",
            allDay = true,
            startDate = "2027-06-24",
            endDate = "2027-06-26",
            version = created.Version,
        })).ReadAsync<EventDto>();
        Assert.True(changed.AllDay);
        Assert.Null(changed.Description);
        Assert.Null(changed.TimeZoneId);
        Assert.Null(changed.StartUtc);
        Assert.Equal((new DateOnly(2027, 6, 24), new DateOnly(2027, 6, 26)), (changed.StartDate, changed.EndDate));

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"{path}?version={created.Version}")).StatusCode);
        Assert.Equal(["version"], (await (await client.DeleteAsync(path)).ErrorsAsync()).Keys);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{path}?version={changed.Version}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task A_stale_change_is_a_conflict_and_changes_nothing()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendarId = await client.PersonalCalendarAsync();
        var created = await client.CreateTimedEventAsync(calendarId, "Stand-up", "2027-06-23T09:00", "2027-06-23T09:15");
        var path = $"{EventsPath}/{created.Id}";
        object Update(string title) => new
        {
            title,
            startLocal = "2027-06-23T09:00",
            endLocal = "2027-06-23T09:15",
            timeZoneId = "Europe/London",
            version = created.Version,
        };

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync(path, Update("First"))).StatusCode);
        var second = await client.PutAsync(path, Update("Second"));
        var reschedule = await client.PostAsync($"{path}/reschedule", new
        {
            startLocal = "2027-06-24T09:00",
            endLocal = "2027-06-24T09:15",
            timeZoneId = "Europe/London",
            version = created.Version,
        });

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reschedule.StatusCode);
        var current = await (await client.GetAsync(path)).ReadAsync<EventDto>();
        Assert.Equal(("First", "2027-06-23T09:00"), (current.Title, current.StartLocal));
    }

    [Fact]
    public async Task A_move_keeps_an_event_timed_or_all_day_and_keeps_its_text()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendarId = await client.PersonalCalendarAsync();
        var timed = await client.CreateTimedEventAsync(calendarId, "Timed", "2027-06-23T09:00", "2027-06-23T10:00");
        var allDay = await client.CreateAllDayEventAsync(calendarId, "All day", "2027-06-23", "2027-06-24");

        var moved = await (await client.PostAsync($"{EventsPath}/{timed.Id}/reschedule", new
        {
            startLocal = "2027-06-25T11:15",
            endLocal = "2027-06-25T12:45",
            timeZoneId = "Europe/London",
            version = timed.Version,
        })).ReadAsync<EventDto>();
        Assert.Equal(("Timed", "2027-06-25T11:15", "2027-06-25T12:45"), (moved.Title, moved.StartLocal, moved.EndLocal));

        var resized = await (await client.PostAsync(
            $"{EventsPath}/{allDay.Id}/reschedule", new { startDate = "2027-06-23", endDate = "2027-06-27", version = allDay.Version }))
            .ReadAsync<EventDto>();
        Assert.Equal(new DateOnly(2027, 6, 27), resized.EndDate);

        // An all-day event is not given times by a move.
        var errors = await (await client.PostAsync($"{EventsPath}/{allDay.Id}/reschedule", new
        {
            startLocal = "2027-06-23T09:00",
            endLocal = "2027-06-23T10:00",
            timeZoneId = "Europe/London",
            version = resized.Version,
        })).ErrorsAsync();
        Assert.Equal(["endDate", "startDate"], errors.Keys.Order());
    }

    [Fact]
    public async Task Invalid_input_is_reported_on_its_field()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendars = await client.CalendarsAsync();
        var personal = calendars[0].Id;

        async Task<Dictionary<string, string[]>> ErrorsAsync(object body) =>
            await (await client.PostAsync(EventsPath, body)).ErrorsAsync();

        var empty = await ErrorsAsync(new { });
        Assert.Equal(["calendarId", "endLocal", "startLocal", "timeZoneId", "title"], empty.Keys.Order());

        var order = await ErrorsAsync(new
        {
            calendarId = personal,
            title = new string('a', 201),
            location = new string('a', 301),
            description = new string('a', 4001),
            startLocal = "2027-06-23T10:00",
            endLocal = "2027-06-23T10:00",
            timeZoneId = "Europe/London",
        });
        Assert.Equal(["description", "endLocal", "location", "title"], order.Keys.Order());

        var allDay = await ErrorsAsync(new { calendarId = personal, title = "x", allDay = true, startDate = "2027-06-23", endDate = "2027-06-23" });
        Assert.Equal(["endDate"], allDay.Keys);

        var formats = await ErrorsAsync(new { calendarId = personal, title = "x", startLocal = "2027-06-23 10:00", endLocal = "tomorrow" });
        Assert.Equal(["endLocal", "startLocal"], formats.Keys.Order());

        var range = await ErrorsAsync(new { calendarId = personal, title = "x", allDay = true, startDate = "1999-12-31", endDate = "2000-01-02" });
        Assert.Equal(["startDate"], range.Keys);

        // The Tasks and Projects calendars hold entries read from tasks and projects, not events.
        foreach (var calendar in calendars.Where(c => c.Kind != "personal"))
        {
            var refused = await ErrorsAsync(new { calendarId = calendar.Id, title = "x", allDay = true, startDate = "2027-06-23", endDate = "2027-06-24" });
            Assert.Equal(["Events cannot be added to this calendar."], refused["calendarId"]);
        }

        var zone = await client.PostAsync(EventsPath, new
        {
            calendarId = personal,
            title = "x",
            startLocal = "2027-06-23T10:00",
            endLocal = "2027-06-23T11:00",
            timeZoneId = "Mars/Olympus_Mons",
        });
        Assert.Equal("invalid_time_zone", (await zone.ReadAsync<JsonElement>(HttpStatusCode.BadRequest)).GetProperty("code").GetString());
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarEvents" WHERE "CalendarId" = $1""", personal));
    }

    [Fact]
    public async Task A_time_the_clocks_skip_is_moved_on_and_the_answer_says_so()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendarId = await client.PersonalCalendarAsync();

        var created = await client.CreateTimedEventAsync(calendarId, "Early", "2027-03-28T01:30", "2027-03-28T03:00");

        Assert.Equal("2027-03-28T02:30", created.StartLocal);
        Assert.Equal(["nonexistent_local_time"], created.Warnings);
        Assert.Empty((await (await client.GetAsync($"{EventsPath}/{created.Id}")).ReadAsync<EventDto>()).Warnings);
    }

    [Fact]
    public async Task The_range_holds_events_task_due_dates_and_project_target_dates()
    {
        var (client, _) = await _factory.NewUserAsync();
        var calendars = await client.CalendarsAsync();
        var (personal, tasksCalendar, projectsCalendar) = (calendars[0].Id, calendars[1].Id, calendars[2].Id);

        var timed = await client.CreateTimedEventAsync(personal, "Timed", $"{Day(1)}T09:00", $"{Day(1)}T10:00", "Etc/UTC");
        var allDay = await client.CreateAllDayEventAsync(personal, "All day", Day(1), Day(3));
        var open = await client.CreateTaskAsync("Open task", dueDate: Day(1));
        var late = await client.CreateTaskAsync("Late task", dueDate: Day(-1));
        var done = await client.CreateTaskAsync("Done task", dueDate: Day(-1));
        await client.CompleteTaskAsync(done.Id);
        var cancelled = await client.CreateTaskAsync("Cancelled task", dueDate: Day(1));
        await client.MoveTaskAsync(cancelled.Id, "cancel", "Not needed");
        await client.CreateTaskAsync("No date");
        var active = await (await client.PostAsync(ProjectsPath, new { name = "Active", targetDate = Day(2) }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        var archived = await (await client.PostAsync(ProjectsPath, new { name = "Archived", targetDate = Day(2) }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        await client.PostAsync($"{ProjectsPath}/{archived.Id}/archive");

        var range = await client.ItemsAsync($"{Day(-2)}T00:00:00Z", $"{Day(5)}T00:00:00Z");

        Assert.False(range.Truncated);
        Assert.Equal(
            ["Done task", "Late task", "All day", "Open task", "Timed", "Active", "Archived"],
            range.Items.Select(i => i.Title));
        var items = range.Items.ToDictionary(i => i.Title);

        Assert.Equal(("event", timed.Id, personal, false, timed.Version), (items["Timed"].Kind, items["Timed"].Id, items["Timed"].CalendarId, items["Timed"].AllDay, items["Timed"].Version));
        Assert.Equal("Etc/UTC", items["Timed"].TimeZoneId);
        Assert.Equal((allDay.StartDate, allDay.EndDate), (items["All day"].StartDate, items["All day"].EndDate));

        Assert.Equal(("task", open.Id, tasksCalendar, true, open.Key, "toDo"), (items["Open task"].Kind, items["Open task"].Id, items["Open task"].CalendarId, items["Open task"].AllDay, items["Open task"].Key, items["Open task"].Status));
        Assert.Equal(open.DueDate!.Value.AddDays(1), items["Open task"].EndDate);
        Assert.Equal(open.Version, items["Open task"].Version);
        Assert.False(items["Open task"].Overdue);
        Assert.True(items["Late task"].Overdue);
        Assert.True(items["Done task"].Completed);
        Assert.False(items["Done task"].Overdue);

        Assert.Equal(("project", active.Id, projectsCalendar, false), (items["Active"].Kind, items["Active"].Id, items["Active"].CalendarId, items["Active"].Archived));
        Assert.True(items["Archived"].Archived);

        // Entries are read from their records: removing the date removes the entry, and nothing is left behind.
        var current = await client.GetTaskAsync(late.Id);
        await client.PutAsync($"{TasksPath}/{late.Id}", new { title = current.Title, version = current.Version });
        await client.DeleteAsync($"{TasksPath}/{open.Id}");
        var after = await client.ItemsAsync($"{Day(-2)}T00:00:00Z", $"{Day(5)}T00:00:00Z");
        Assert.DoesNotContain(after.Items, i => i.Title is "Late task" or "Open task");
    }

    [Fact]
    public async Task Days_are_compared_in_the_users_zone_and_the_end_of_a_range_is_exclusive()
    {
        var (client, _) = await _factory.NewUserAsync();
        var personal = await client.PersonalCalendarAsync();
        await client.PutAsync("/api/v1/me/preferences", new { theme = "system", accent = "blue", timeZoneId = "Pacific/Auckland" });
        await client.CreateAllDayEventAsync(personal, "Before", "2027-06-09", "2027-06-10");
        await client.CreateAllDayEventAsync(personal, "First day", "2027-06-10", "2027-06-11");
        await client.CreateAllDayEventAsync(personal, "Last day", "2027-06-11", "2027-06-12");
        await client.CreateAllDayEventAsync(personal, "After", "2027-06-12", "2027-06-13");
        await client.CreateTimedEventAsync(personal, "Ends at the start", "2027-06-09T23:00", "2027-06-10T00:00", "Pacific/Auckland");
        await client.CreateTimedEventAsync(personal, "Over the start", "2027-06-09T23:00", "2027-06-10T00:15", "Pacific/Auckland");
        await client.CreateTimedEventAsync(personal, "Starts at the end", "2027-06-12T00:00", "2027-06-12T01:00", "Pacific/Auckland");

        // 10 and 11 June in Auckland, which is twelve hours ahead of UTC.
        var range = await client.ItemsAsync("2027-06-09T12:00:00Z", "2027-06-11T12:00:00Z");

        Assert.Equal(["Over the start", "First day", "Last day"], range.Items.Select(i => i.Title));
    }

    [Theory]
    [InlineData("", "from,to")]
    [InlineData("?from=2027-06-01T00:00:00Z", "to")]
    [InlineData("?from=2027-06-02T00:00:00Z&to=2027-06-01T00:00:00Z", "to")]
    [InlineData("?from=2027-06-01T00:00:00Z&to=2027-09-03T00:00:00Z", "to")]
    [InlineData("?from=2027-06-01&to=2027-06-02", "from,to")]
    [InlineData("?from=2027-06-01T00:00:00&to=2027-06-02T00:00:00", "from,to")]
    [InlineData("?from=0001-01-01T00:00:00Z&to=0001-01-02T00:00:00Z", "from")]
    public async Task A_range_that_is_not_allowed_is_a_validation_problem(string query, string fields)
    {
        var (client, _) = await _factory.NewUserAsync();

        var errors = await (await client.GetAsync($"{ItemsPath}{query}")).ErrorsAsync();

        Assert.Equal(fields.Split(','), errors.Keys.Order());
    }

    [Fact]
    public async Task A_range_of_93_days_is_allowed()
    {
        var (client, _) = await _factory.NewUserAsync();

        Assert.Empty((await client.ItemsAsync("2027-06-01T00:00:00Z", "2027-09-02T00:00:00Z")).Items);
    }

    [Fact]
    public async Task A_large_range_is_cut_at_the_limit_and_read_quickly()
    {
        var (client, id) = await _factory.NewUserAsync();
        var personal = await client.PersonalCalendarAsync();
        await Sql.ExecuteAsync(
            """
            INSERT INTO "CalendarEvents" ("Id", "OwnerId", "CalendarId", "Origin", "Title", "IsAllDay", "StartLocal", "EndLocal", "TimeZoneId", "StartUtc", "EndUtc", "CreatedUtc", "UpdatedUtc")
            SELECT gen_random_uuid(), $1, $2, 'Nexus', 'Event ' || n, false, at, at + interval '30 minutes', 'Etc/UTC', at AT TIME ZONE 'UTC', (at + interval '30 minutes') AT TIME ZONE 'UTC', now(), now()
            FROM (SELECT n, timestamp '2027-06-01' + n * interval '1 hour' AS at FROM generate_series(1, 2000) n) events
            """,
            id, personal);
        await Sql.ExecuteAsync("""INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber") VALUES ($1, 'PERF', 500)""", id);
        await Sql.ExecuteAsync(
            """
            INSERT INTO "Tasks" ("Id", "OwnerId", "Title", "Status", "KeyPrefix", "KeyNumber", "DueDate", "CreatedUtc", "UpdatedUtc")
            SELECT gen_random_uuid(), $1, 'Task ' || n, 0, 'PERF', n, date '2027-06-01' + (n % 80), now(), now() FROM generate_series(1, 500) n
            """,
            id);
        await Sql.ExecuteAsync(
            """
            INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber") SELECT $1, 'P' || n, 0 FROM generate_series(1, 200) n
            """,
            id);
        await Sql.ExecuteAsync(
            """
            INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "KeyPrefix", "TargetDate", "CreatedUtc", "UpdatedUtc")
            SELECT gen_random_uuid(), $1, 'Project ' || n, 'Active', 'P' || n, date '2027-06-01' + (n % 80), now(), now() FROM generate_series(1, 200) n
            """,
            id);
        await client.ItemsAsync("2027-01-01T00:00:00Z", "2027-01-02T00:00:00Z");

        var clock = Stopwatch.StartNew();
        var range = await client.ItemsAsync("2027-06-01T00:00:00Z", "2027-09-02T00:00:00Z");
        clock.Stop();

        TestContext.Current.TestOutputHelper?.WriteLine($"Range read of 2,700 records: {clock.ElapsedMilliseconds} ms.");
        Assert.True(range.Truncated);
        Assert.Equal(2000, range.Items.Count);
        // The target on the development machine is 300 ms. The limit here only catches a change of order of magnitude.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"The range read took {clock.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task Titles_descriptions_and_locations_are_never_logged()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)),
        };
        var (client, _) = await factory.NewUserAsync();
        var calendarId = await client.PersonalCalendarAsync();

        var created = await (await client.PostAsync(EventsPath, new
        {
            calendarId,
            title = "zebra-title",
            description = "zebra-description",
            location = "zebra-location",
            startDate = "2027-06-23",
            endDate = "2027-06-24",
            allDay = true,
        })).ReadAsync<EventDto>(HttpStatusCode.Created);
        await client.ItemsAsync("2027-06-01T00:00:00Z", "2027-07-01T00:00:00Z");
        await client.DeleteAsync($"{EventsPath}/{created.Id}?version={created.Version}");

        var text = string.Join('\n', logs.Entries.Select(e =>
            $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));
        Assert.Contains($"Event {created.Id} created.", text);
        Assert.Contains($"Event {created.Id} deleted.", text);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
    }
}
