using System.Net;
using System.Text.Json.Nodes;
using Nexus.Api.Tests.Support;
using Nexus.Application.Calendars.Google;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.GoogleRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Writing to Google: the outbox, what is sent, and what happens when both sides changed.</summary>
public sealed class GoogleWriteTests : IAsyncDisposable
{
    private const string Mine = FakeGoogle.Primary;
    private const string March = "2027-03-01T00:00:00Z";
    private const string April = "2027-04-01T00:00:00Z";

    private readonly FakeGoogle _google = new();
    private readonly NexusApiFactory _factory;

    public GoogleWriteTests() => _factory = GoogleRequests.Factory(_google);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Session(TestClient Client, Guid Id, Guid Calendar);

    /// <summary>A user with the primary calendar chosen and read once.</summary>
    private async Task<Session> ConnectedAsync()
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        var calendar = await client.SelectGoogleCalendarAsync(Mine);
        await _factory.SyncAsync(id);
        _google.Requests.Clear();
        return new Session(client, id, calendar.CalendarId);
    }

    /// <summary>A timed event that Google already has, read into NEXUS.</summary>
    private async Task<(Session Session, ItemDto Item)> WithEventAsync(JsonObject? googleEvent = null)
    {
        _google.Put(Mine, googleEvent ?? FakeGoogle.Timed("theirs", "Review", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"));
        var session = await ConnectedAsync();
        var item = (await ItemsAsync(session.Client)).First();
        return (session, item);
    }

    private static async Task<List<ItemDto>> ItemsAsync(TestClient client) =>
        [.. (await client.ItemsAsync(March, April)).Items.Where(i => i.Origin == "google").OrderBy(i => i.StartUtc)];

    private static async Task<EventDto> EventAsync(TestClient client, Guid id, string? occurrence = null) =>
        await (await client.GetAsync($"{EventsPath}/{id}{(occurrence is null ? "" : $"?occurrenceStart={occurrence}")}"))
            .ReadAsync<EventDto>();

    private static object Body(
        Guid calendarId, string title, string start = "2027-03-02T09:00", string end = "2027-03-02T10:00",
        string? version = null, object? recurrence = null, string? description = null) =>
        new { calendarId, title, startLocal = start, endLocal = end, timeZoneId = "Europe/London", version, recurrence, description };

    private static async Task<EventDto> CreateAsync(Session session, string title, object? recurrence = null) =>
        await (await session.Client.PostAsync(EventsPath, Body(session.Calendar, title, recurrence: recurrence)))
            .ReadAsync<EventDto>(HttpStatusCode.Created);

    // A new title and nothing else: the times are sent back as the entry has them.
    private static async Task<EventDto> RenameAsync(
        Session session, ItemDto item, string title, string query = "", object? recurrence = null) =>
        await (await session.Client.PutAsync(
                $"{EventsPath}/{item.Id}{query}",
                Body(session.Calendar, title, $"{item.StartUtc:yyyy-MM-dd'T'HH:mm}", $"{item.EndUtc:yyyy-MM-dd'T'HH:mm}", item.Version, recurrence)))
            .ReadAsync<EventDto>();

    private static async Task<List<string>> KindsAsync(Session session) =>
        [.. (await session.Client.NoticesAsync()).Select(n => n.Kind)];

    private static string Text(JsonObject? googleEvent, string name) => googleEvent![name]!.GetValue<string>();

    [Fact]
    public async Task A_new_event_is_saved_at_once_and_then_created_in_google_under_an_identifier_nexus_chose()
    {
        var session = await ConnectedAsync();

        var created = await CreateAsync(session, "Planning");

        Assert.Equal(("google", "pending"), (created.Origin, created.Sync));
        Assert.Equal("pending", Assert.Single(await ItemsAsync(session.Client)).Sync);
        Assert.Empty(_google.Writes());

        Assert.Equal(SyncOutcome.Completed, await _factory.SyncAsync(session.Id));

        var write = Assert.Single(_google.Writes());
        Assert.Equal("POST", write.Method);
        Assert.Contains("sendUpdates=none", write.Url);
        var stored = Assert.Single(_google.All(Mine));
        Assert.Matches("^[a-v0-9]{5,1024}$", Text(stored, "id"));
        Assert.Equal(("Planning", "Europe/London"), (Text(stored, "summary"), stored["start"]!["timeZone"]!.GetValue<string>()));
        var item = Assert.Single(await ItemsAsync(session.Client));
        Assert.Equal(("sent", "Planning"), (item.Sync, item.Title));
        Assert.NotNull((await EventAsync(session.Client, item.Id)).WebLink);
    }

    [Fact]
    public async Task An_edit_sends_only_what_changed_if_google_has_not_changed()
    {
        var googleEvent = FakeGoogle.Timed("theirs", "Review", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z");
        googleEvent["reminders"] = new JsonObject { ["useDefault"] = false };
        googleEvent["attendees"] = new JsonArray(
            new JsonObject { ["email"] = "guest@example.test" },
            new JsonObject { ["email"] = Mine, ["self"] = true },
            new JsonObject { ["email"] = "room@example.test", ["resource"] = true });
        var (session, item) = await WithEventAsync(googleEvent);
        Assert.Equal(1, (await EventAsync(session.Client, item.Id)).GuestCount);

        await RenameAsync(session, item, "Renamed");
        await _factory.SyncAsync(session.Id);

        var write = Assert.Single(_google.Writes());
        Assert.Equal(("PATCH", """{"summary":"Renamed"}"""), (write.Method, write.Body));
        Assert.Contains("sendUpdates=none", write.Url);
        var stored = _google.Stored(Mine, "theirs");
        Assert.NotNull(stored!["reminders"]);
        Assert.Equal(3, stored["attendees"]!.AsArray().Count);
        Assert.Empty(await session.Client.NoticesAsync());
        // Nothing about who the guests are is stored.
        var row = (await Sql.QueryAsync("""SELECT row_to_json(e)::text FROM "CalendarEvents" e WHERE "OwnerId" = $1""", session.Id)).Single();
        Assert.DoesNotContain("guest@example.test", (string)row[0]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_move_and_a_deletion_reach_google_and_the_deleted_event_does_not_come_back()
    {
        var (session, item) = await WithEventAsync();
        var moved = await (await session.Client.PostAsync(
            $"{EventsPath}/{item.Id}/reschedule",
            new { startLocal = "2027-03-03T11:00", endLocal = "2027-03-03T12:00", timeZoneId = "Europe/London", version = item.Version }))
            .ReadAsync<EventDto>();
        await _factory.SyncAsync(session.Id);
        Assert.StartsWith("2027-03-03T11:00", _google.Stored(Mine, "theirs")!["start"]!["dateTime"]!.GetValue<string>());

        var current = Assert.Single(await ItemsAsync(session.Client));
        var response = await session.Client.DeleteAsync($"{EventsPath}/{item.Id}?version={current.Version}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await ItemsAsync(session.Client));
        await _factory.SyncAsync(session.Id);
        Assert.Equal("cancelled", Text(_google.Stored(Mine, "theirs"), "status"));
        Assert.Empty(await ItemsAsync(session.Client));
        Assert.Equal("Europe/London", moved.TimeZoneId);
    }

    [Fact]
    public async Task An_event_deleted_before_it_was_sent_is_never_asked_of_google()
    {
        var session = await ConnectedAsync();
        var created = await CreateAsync(session, "Never mind");

        await session.Client.DeleteAsync($"{EventsPath}/{created.Id}?version={created.Version}");
        await _factory.SyncAsync(session.Id);

        Assert.Empty(_google.Writes());
    }

    [Fact]
    public async Task A_create_whose_answer_was_lost_is_not_created_twice()
    {
        var session = await ConnectedAsync();
        await CreateAsync(session, "Once");
        _google.LoseNextWriteResponse = true;

        await _factory.SyncAsync(session.Id);
        Assert.Equal("pending", Assert.Single(await ItemsAsync(session.Client)).Sync);
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await _factory.SyncAsync(session.Id);

        Assert.Single(_google.All(Mine));
        Assert.Equal("sent", Assert.Single(await ItemsAsync(session.Client)).Sync);
    }

    [Fact]
    public async Task A_change_that_cannot_be_sent_now_waits_longer_and_is_sent_later()
    {
        var (session, item) = await WithEventAsync();
        await RenameAsync(session, item, "Later");
        _google.Failures.Add(("/events/theirs", HttpStatusCode.ServiceUnavailable, "{}"));

        Assert.Equal(SyncOutcome.Failed, await _factory.SyncAsync(session.Id));
        await _factory.SyncAsync(session.Id);

        // Not tried again until its wait is over, and what the user wrote stays meanwhile.
        Assert.Empty(_google.Writes());
        Assert.Equal(("Later", "pending"), ((await ItemsAsync(session.Client))[0].Title, (await ItemsAsync(session.Client))[0].Sync));
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await _factory.SyncAsync(session.Id);
        Assert.Equal("Later", Text(_google.Stored(Mine, "theirs"), "summary"));
    }

    [Fact]
    public async Task When_google_changed_it_later_google_wins_and_the_user_is_told()
    {
        var (session, item) = await WithEventAsync();
        await RenameAsync(session, item, "Here");
        _google.Put(Mine, FakeGoogle.Timed("theirs", "There", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"), DateTimeOffset.UtcNow.AddHours(1));

        await _factory.SyncAsync(session.Id);

        Assert.Empty(_google.Writes());
        Assert.Equal(("There", "sent"), ((await ItemsAsync(session.Client))[0].Title, (await ItemsAsync(session.Client))[0].Sync));
        var notice = Assert.Single(await session.Client.NoticesAsync());
        Assert.Equal(("editReplacedByProvider", "Here"), (notice.Kind, notice.Subject));
    }

    [Fact]
    public async Task When_the_change_here_is_later_it_is_sent_and_the_user_is_told()
    {
        var (session, item) = await WithEventAsync();
        var theirs = FakeGoogle.Timed("theirs", "There", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z");
        theirs["location"] = "Room 1";
        _google.Put(Mine, theirs);
        await RenameAsync(session, item, "Here");

        await _factory.SyncAsync(session.Id);

        var stored = _google.Stored(Mine, "theirs");
        // Only the title was changed here, so Google keeps its own change to the rest.
        Assert.Equal(("Here", "Room 1"), (Text(stored, "summary"), Text(stored, "location")));
        Assert.Equal(["providerChangeReplaced"], await KindsAsync(session));
    }

    [Theory]
    // Changed at Google after it was deleted here: it comes back. Changed before: it is deleted.
    [InlineData(1, "confirmed", "Changed")]
    [InlineData(-1, "cancelled", null)]
    public async Task A_deletion_and_a_change_that_cross_go_to_the_later_one(int hoursFromNow, string status, string? shown)
    {
        var (session, item) = await WithEventAsync();
        await session.Client.DeleteAsync($"{EventsPath}/{item.Id}?version={item.Version}");
        _google.Put(
            Mine, FakeGoogle.Timed("theirs", "Changed", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"),
            DateTimeOffset.UtcNow.AddHours(hoursFromNow));

        await _factory.SyncAsync(session.Id);

        Assert.Equal(status, Text(_google.Stored(Mine, "theirs"), "status"));
        Assert.Equal(shown is null ? [] : [shown], (await ItemsAsync(session.Client)).Select(i => i.Title));
        Assert.Equal(["deleteReplaced"], await KindsAsync(session));
    }

    [Fact]
    public async Task When_google_deleted_it_later_it_stays_deleted()
    {
        var (session, item) = await WithEventAsync();
        await RenameAsync(session, item, "Here");
        _google.Delete(Mine, "theirs", DateTimeOffset.UtcNow.AddHours(1));

        await _factory.SyncAsync(session.Id);

        Assert.Empty(await ItemsAsync(session.Client));
        Assert.Empty(_google.Writes());
        Assert.Equal(["editReplacedByProvider"], await KindsAsync(session));
    }

    [Fact]
    public async Task When_google_deleted_it_earlier_it_is_created_again()
    {
        var (session, item) = await WithEventAsync();
        _google.Delete(Mine, "theirs");
        await RenameAsync(session, item, "Kept");

        await _factory.SyncAsync(session.Id);

        var stored = Assert.Single(_google.All(Mine), e => e["status"]!.GetValue<string>() == "confirmed");
        Assert.Equal("Kept", Text(stored, "summary"));
        Assert.Equal("Kept", Assert.Single(await ItemsAsync(session.Client)).Title);
        Assert.Equal(["providerChangeReplaced"], await KindsAsync(session));
    }

    [Fact]
    public async Task A_refused_change_is_shown_as_not_sent_and_can_be_given_up()
    {
        var (session, item) = await WithEventAsync();
        await RenameAsync(session, item, "Mine");
        _google.Failures.Add(("/events/theirs?", HttpStatusCode.Forbidden, """{"error":{"errors":[{"reason":"forbidden"}]}}"""));

        await _factory.SyncAsync(session.Id);

        var shown = await EventAsync(session.Client, item.Id);
        Assert.Equal(("Mine", "failed", "calendar_read_only"), (shown.Title, shown.Sync, shown.SyncError));
        Assert.False((await ItemsAsync(session.Client))[0].Editable);
        Assert.False((await session.Client.GoogleCalendarsAsync()).Single(c => c.Name == Mine).CanModify);
        Assert.Equal(["writeFailed"], await KindsAsync(session));
        var status = await (await session.Client.GetAsync(GooglePath)).ReadAsync<GoogleStatusDto>();
        Assert.Equal(1, status.UnsentChanges);

        var (other, _) = await _factory.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{EventsPath}/{item.Id}/discard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{EventsPath}/{item.Id}/retry")).StatusCode);
        Assert.Empty(await other.NoticesAsync());
        var notice = (await session.Client.NoticesAsync())[0];
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/v1/calendar/notices/{notice.Id}/dismiss")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await session.Client.PostAsync($"{EventsPath}/{item.Id}/discard")).StatusCode);
        await _factory.SyncAsync(session.Id);
        Assert.Equal(("Review", "sent"), ((await ItemsAsync(session.Client))[0].Title, (await ItemsAsync(session.Client))[0].Sync));
        Assert.Equal(HttpStatusCode.NoContent, (await session.Client.PostAsync($"/api/v1/calendar/notices/{notice.Id}/dismiss")).StatusCode);
        Assert.Empty(await session.Client.NoticesAsync());
    }

    [Fact]
    public async Task A_refused_change_can_be_sent_again()
    {
        var (session, item) = await WithEventAsync();
        await RenameAsync(session, item, "Again");
        _google.Failures.Add(("/events/theirs?", HttpStatusCode.BadRequest, "{}"));
        await _factory.SyncAsync(session.Id);
        Assert.Equal("failed", (await EventAsync(session.Client, item.Id)).Sync);

        Assert.Equal(HttpStatusCode.NoContent, (await session.Client.PostAsync($"{EventsPath}/{item.Id}/retry")).StatusCode);
        await _factory.SyncAsync(session.Id);

        Assert.Equal("Again", Text(_google.Stored(Mine, "theirs"), "summary"));
        Assert.Equal("sent", (await EventAsync(session.Client, item.Id)).Sync);
    }

    [Fact]
    public async Task A_new_series_and_each_scope_of_change_reach_google()
    {
        var session = await ConnectedAsync();
        await CreateAsync(session, "Stand-up", new { frequency = "weekly", weekdays = new[] { "tu" }, ends = "after", count = 4 });
        await _factory.SyncAsync(session.Id);
        var series = Assert.Single(_google.All(Mine));
        var seriesId = Text(series, "id");
        Assert.StartsWith("RRULE:FREQ=WEEKLY;BYDAY=TU;UNTIL=", series["recurrence"]![0]!.GetValue<string>());
        var items = await ItemsAsync(session.Client);
        Assert.Equal(4, items.Count);

        // One occurrence.
        var one = await RenameAsync(session, items[1], "Stand-up (moved)", $"?scope=occurrence&occurrenceStart={items[1].OccurrenceStart}");
        Assert.Equal("pending", one.Sync);
        _google.Requests.Clear();
        await _factory.SyncAsync(session.Id);
        var patch = Assert.Single(_google.Writes());
        Assert.Contains($"{seriesId}_20270309T090000Z", patch.Url);
        Assert.Equal("""{"summary":"Stand-up (moved)"}""", patch.Body);

        // Removing one occurrence.
        items = await ItemsAsync(session.Client);
        Assert.Equal("Stand-up (moved)", items[1].Title);
        await session.Client.DeleteAsync(
            $"{EventsPath}/{items[2].Id}?version={items[2].Version}&scope=occurrence&occurrenceStart={items[2].OccurrenceStart}");
        _google.Requests.Clear();
        await _factory.SyncAsync(session.Id);
        Assert.Equal("DELETE", Assert.Single(_google.Writes()).Method);
        Assert.Equal(3, (await ItemsAsync(session.Client)).Count);

        // This and following: the old series ends, a new one is created, and then the removed occurrence is removed
        // from the new one too.
        items = await ItemsAsync(session.Client);
        var shown = await EventAsync(session.Client, items[1].Id, items[1].OccurrenceStart);
        await RenameAsync(
            session, items[1], "Later stand-up", $"?scope=following&occurrenceStart={items[1].OccurrenceStart}",
            new { frequency = "weekly", weekdays = new[] { "tu" }, ends = "onDate", until = shown.Recurrence!.Until });
        _google.Requests.Clear();
        await _factory.SyncAsync(session.Id);
        var writes = _google.Writes();
        // The old series ends first. Only then is anything that depends on that sent.
        Assert.Equal("PATCH", writes[0].Method);
        Assert.Contains("UNTIL=", writes[0].Body);
        var created = writes.FindIndex(w => w.Method == "POST");
        Assert.Contains("Later stand-up", writes[created].Body);
        // The changed occurrence that the old series no longer reaches, and the removed one of the new series.
        var removed = writes.Select((w, at) => (w, at)).Where(x => x.w.Method == "DELETE").ToList();
        Assert.Equal(2, removed.Count);
        Assert.Contains(removed, x => x.w.Url.Contains($"{seriesId}_20270309T090000Z", StringComparison.Ordinal));
        Assert.Contains(removed, x => x.at > created && x.w.Url.Contains("_20270316T090000Z", StringComparison.Ordinal)
            && !x.w.Url.Contains(seriesId, StringComparison.Ordinal));
        Assert.Equal(4, writes.Count);
        items = await ItemsAsync(session.Client);
        Assert.Equal(["Stand-up", "Later stand-up", "Later stand-up"], items.Select(i => i.Title));
        Assert.All(items, i => Assert.Equal("sent", i.Sync));

        // The whole of the first series.
        items = await ItemsAsync(session.Client);
        var first = items.First(i => i.Title == "Stand-up");
        var deleted = await session.Client.DeleteAsync($"{EventsPath}/{first.Id}?version={first.Version}&scope=series");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await _factory.SyncAsync(session.Id);
        Assert.Equal("cancelled", Text(_google.Stored(Mine, seriesId), "status"));
    }

    [Fact]
    public async Task A_series_nexus_cannot_describe_is_changed_in_google_only_but_can_be_deleted_whole()
    {
        var series = FakeGoogle.Timed("odd", "Odd", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z");
        series["recurrence"] = new JsonArray("RRULE:FREQ=MONTHLY;BYSETPOS=1;BYDAY=TU");
        var (session, item) = await WithEventAsync(series);
        Assert.False(item.Editable);

        var edit = await session.Client.PutAsync(
            $"{EventsPath}/{item.Id}?scope=series&occurrenceStart={item.OccurrenceStart}",
            Body(session.Calendar, "No", version: item.Version));
        var delete = await session.Client.DeleteAsync($"{EventsPath}/{item.Id}?version={item.Version}&scope=series");

        Assert.Equal("recurrence_not_editable", await edit.CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Fact]
    public async Task Changes_are_refused_without_permission_or_a_working_connection()
    {
        var (session, item) = await WithEventAsync();
        var reader = await session.Client.SelectGoogleCalendarAsync("Holidays");

        var intoReader = await session.Client.PostAsync(EventsPath, Body(reader.CalendarId, "No"));
        var allow = await session.Client.PutAsync(
            $"{GooglePath}/calendars/{reader.CalendarId}", new { canModify = true, version = reader.Version });
        await Sql.ExecuteAsync("""UPDATE "CalendarAccounts" SET "Status" = 'NeedsReconnection' WHERE "OwnerId" = $1""", session.Id);
        var offline = await session.Client.PutAsync($"{EventsPath}/{item.Id}", Body(session.Calendar, "No", version: item.Version));

        Assert.Equal("calendar_read_only", await intoReader.CodeAsync(HttpStatusCode.Forbidden));
        Assert.Equal(HttpStatusCode.BadRequest, allow.StatusCode);
        Assert.Equal("google_reauthorisation_required", await offline.CodeAsync(HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Unchoosing_a_calendar_or_disconnecting_drops_what_was_still_to_be_sent()
    {
        var session = await ConnectedAsync();
        await CreateAsync(session, "Dropped");

        await session.Client.SelectGoogleCalendarAsync(Mine, selected: false);
        await session.Client.SelectGoogleCalendarAsync(Mine);
        await _factory.SyncAsync(session.Id);
        Assert.Empty(_google.Writes());

        await CreateAsync(session, "Also dropped");
        await session.Client.PostAsync($"{GooglePath}/disconnect", new { confirm = true });

        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarSyncOperations" WHERE "OwnerId" = $1""", session.Id));
    }
}
