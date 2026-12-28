using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Authentication;
using Nexus.Api.Tests.Support;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Ownership;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.GoogleRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Reading Google into the calendar: choosing calendars, full and incremental sync, and what can go wrong.</summary>
public sealed class GoogleSyncTests : IAsyncDisposable
{
    private readonly FakeGoogle _google = new();
    private readonly NexusApiFactory _factory;

    public GoogleSyncTests() => _factory = GoogleRequests.Factory(_google);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>A user with Google connected and the named calendars chosen.</summary>
    private async Task<(TestClient Client, Guid Id)> ConnectedAsync(params string[] calendars)
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        foreach (var name in calendars)
        {
            await client.SelectGoogleCalendarAsync(name);
        }

        return (client, id);
    }

    private const string March = "2027-03-01T00:00:00Z";
    private const string April = "2027-04-01T00:00:00Z";
    private const string May = "2027-05-01T00:00:00Z";

    private static async Task<List<string>> TitlesAsync(TestClient client) =>
        [.. (await client.ItemsAsync(March, April)).Items.Where(i => i.Origin == "google").Select(i => i.Title).Order(StringComparer.Ordinal)];

    private List<string> EventRequests() =>
        [.. _google.Requests.Where(r => r.Url.Contains("/events?", StringComparison.Ordinal)).Select(r => r.Url)];

    private static JsonObject Timed(string id, string title, string day) =>
        FakeGoogle.Timed(id, title, $"{day}T09:00:00Z", $"{day}T10:00:00Z");

    [Fact]
    public async Task Only_chosen_calendars_are_read_and_their_events_are_read_only_plain_text()
    {
        var timed = Timed("a", "Dentist", "2027-03-02");
        timed["description"] = "<p>Bring <b>the form</b></p><p>Room 2 &amp; 3</p><script>alert(1)</script>";
        timed["location"] = "Clinic";
        _google.Put("work@example.test", timed);
        var untitled = FakeGoogle.AllDay("b", "  ", "2027-03-03", "2027-03-05");
        untitled["htmlLink"] = "javascript:alert(1)";
        _google.Put("work@example.test", untitled);
        _google.Put("holidays@example.test", FakeGoogle.AllDay("c", "Holiday", "2027-03-08", "2027-03-09"));
        var (client, id) = await ConnectedAsync("Work");

        Assert.Equal(SyncOutcome.Completed, await _factory.SyncAsync(id));

        var items = (await client.ItemsAsync(March, April)).Items.Where(i => i.Origin == "google").ToList();
        Assert.Equal(["(No title)", "Dentist"], items.Select(i => i.Title).Order(StringComparer.Ordinal));
        // A writer may change these, so NEXUS offers to.
        Assert.All(items, i => Assert.True(i.Editable));
        Assert.All(EventRequests(), url => Assert.Contains("work%40example.test", url));
        var dentist = await (await client.GetAsync($"{EventsPath}/{items.Single(i => i.Title == "Dentist").Id}")).ReadAsync<EventDto>();
        Assert.Equal(("google", "Bring the form\nRoom 2 & 3", "Clinic"), (dentist.Origin, dentist.Description, dentist.Location));
        Assert.Equal("https://calendar.google.com/calendar/event?eid=a", dentist.WebLink);
        Assert.Equal(("2027-03-02T09:00", "Europe/London"), (dentist.StartLocal, dentist.TimeZoneId));
        var other = await (await client.GetAsync($"{EventsPath}/{items.Single(i => i.Title == "(No title)").Id}")).ReadAsync<EventDto>();
        Assert.Null(other.WebLink);
        var calendar = (await client.CalendarsAsync()).Single(c => c.Name == "Work");
        Assert.Equal(("google", true, true, "writer"), (calendar.Kind, calendar.IsSelected, calendar.CanModify, calendar.AccessRole));
    }

    [Fact]
    public async Task A_second_read_asks_only_for_changes_and_applies_additions_edits_and_deletions()
    {
        _google.Put(FakeGoogle.Primary, Timed("keep", "Kept", "2027-03-02"));
        _google.Put(FakeGoogle.Primary, Timed("edit", "Before", "2027-03-03"));
        _google.Put(FakeGoogle.Primary, Timed("delete", "Deleted", "2027-03-04"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        Assert.Equal(["Before", "Deleted", "Kept"], await TitlesAsync(client));

        _google.Put(FakeGoogle.Primary, Timed("edit", "After", "2027-03-05"));
        _google.Delete(FakeGoogle.Primary, "delete");
        _google.Put(FakeGoogle.Primary, Timed("new", "Added", "2027-03-06"));
        _google.Requests.Clear();
        await _factory.SyncAsync(id);

        Assert.Equal(["Added", "After", "Kept"], await TitlesAsync(client));
        Assert.Contains("syncToken=", Assert.Single(EventRequests()));
    }

    [Fact]
    public async Task A_calendar_over_several_pages_is_read_whole_before_the_token_moves_on()
    {
        _google.PageSize = 2;
        foreach (var day in Enumerable.Range(1, 5))
        {
            _google.Put(FakeGoogle.Primary, Timed($"e{day}", $"Event {day}", $"2027-03-0{day}"));
        }

        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        // The last page fails once.
        _google.Failures.Add(("pageToken=4", HttpStatusCode.ServiceUnavailable, "{}"));

        Assert.Equal(SyncOutcome.Failed, await _factory.SyncAsync(id));
        Assert.Null(await Sql.ScalarAsync("""SELECT "SyncToken" FROM "ExternalCalendarSyncStates" WHERE "OwnerId" = $1""", id) as string);
        Assert.Equal(4, (await TitlesAsync(client)).Count);

        Assert.Equal(SyncOutcome.Completed, await _factory.SyncAsync(id));
        Assert.Equal(5, (await TitlesAsync(client)).Count);
    }

    [Fact]
    public async Task An_expired_sync_token_leads_to_a_full_read_that_drops_what_google_no_longer_has()
    {
        _google.Put(FakeGoogle.Primary, Timed("stays", "Stays", "2027-03-02"));
        _google.Put(FakeGoogle.Primary, Timed("goes", "Goes", "2027-03-03"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);

        _google.Forget(FakeGoogle.Primary, "goes");
        _google.ExpireSyncTokens();
        _google.Requests.Clear();

        Assert.Equal(SyncOutcome.Completed, await _factory.SyncAsync(id));
        Assert.Equal(["Stays"], await TitlesAsync(client));
        Assert.Equal(2, EventRequests().Count);
        Assert.DoesNotContain("syncToken=", EventRequests()[1]);
    }

    [Fact]
    public async Task A_day_after_the_last_full_read_everything_is_read_again()
    {
        _google.Put(FakeGoogle.Primary, Timed("goes", "Goes", "2027-03-03"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        _google.Forget(FakeGoogle.Primary, "goes");

        await Sql.ExecuteAsync(
            """UPDATE "ExternalCalendarSyncStates" SET "LastFullSyncUtc" = "LastFullSyncUtc" - interval '25 hours' WHERE "OwnerId" = $1""", id);
        await _factory.SyncAsync(id);

        Assert.Empty(await TitlesAsync(client));
    }

    [Fact]
    public async Task A_series_shows_its_occurrences_with_the_changed_cancelled_excluded_and_last_ones_as_google_has_them()
    {
        var series = FakeGoogle.Timed("s", "Stand-up", "2027-03-01T09:00:00Z", "2027-03-01T09:30:00Z");
        series["recurrence"] = new JsonArray("RRULE:FREQ=WEEKLY;WKST=SU;BYDAY=MO;UNTIL=20270329T080000Z", "EXDATE;TZID=Europe/London:20270322T090000");
        var moved = FakeGoogle.Timed("s_20270308T090000Z", "Stand-up (moved)", "2027-03-09T11:00:00Z", "2027-03-09T11:30:00Z");
        moved["recurringEventId"] = "s";
        moved["originalStartTime"] = new JsonObject { ["dateTime"] = "2027-03-08T09:00:00Z", ["timeZone"] = "Europe/London" };
        var cancelled = new JsonObject
        {
            ["id"] = "s_20270315T090000Z",
            ["status"] = "cancelled",
            ["recurringEventId"] = "s",
            ["originalStartTime"] = new JsonObject { ["dateTime"] = "2027-03-15T09:00:00Z" },
        };
        // The changed occurrences come before their series.
        _google.PageSize = 1;
        _google.Put(FakeGoogle.Primary, moved);
        _google.Put(FakeGoogle.Primary, cancelled);
        _google.Put(FakeGoogle.Primary, series);
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);

        await _factory.SyncAsync(id);

        // 29 March is after the clocks change: 09:00 there is 08:00 UTC, which is exactly the end.
        var items = (await client.ItemsAsync(March, May)).Items.Where(i => i.Origin == "google").ToList();
        Assert.Equal(
            ["2027-03-01 09:00 Stand-up", "2027-03-09 11:00 Stand-up (moved)", "2027-03-29 08:00 Stand-up"],
            items.OrderBy(i => i.StartUtc).Select(i => $"{i.StartUtc:yyyy-MM-dd HH:mm} {i.Title}"));
        Assert.All(items, i => Assert.True(i.IsRecurring));

        var master = items.First(i => i.OccurrenceStart == "2027-03-01T09:00").Id;
        var one = await (await client.GetAsync($"{EventsPath}/{master}?occurrenceStart=2027-03-29T09:00")).ReadAsync<EventDto>();
        Assert.Equal(("2027-03-29T09:00", "weekly"), (one.StartLocal, one.Recurrence?.Frequency));
        var gone = await client.GetAsync($"{EventsPath}/{master}?occurrenceStart=2027-03-15T09:00");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        // The series is deleted at Google, and its changed occurrences go with it.
        _google.Delete(FakeGoogle.Primary, "s");
        await _factory.SyncAsync(id);
        Assert.Empty(await TitlesAsync(client));
    }

    [Theory]
    [InlineData("RRULE:FREQ=HOURLY;INTERVAL=2")]
    [InlineData("RRULE:FREQ=NEVER")]
    public async Task A_series_that_cannot_be_expanded_is_shown_once_with_a_notice(string rule)
    {
        var series = Timed("s", "Odd", "2027-03-02");
        series["recurrence"] = new JsonArray(rule);
        _google.Put(FakeGoogle.Primary, series);
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);

        await _factory.SyncAsync(id);

        var item = Assert.Single((await client.ItemsAsync(March, April)).Items);
        Assert.Equal(("series_not_expandable", "2027-03-02T09:00"), (item.Status, item.OccurrenceStart));
        var shown = await client.GetAsync($"{EventsPath}/{item.Id}?occurrenceStart={item.OccurrenceStart}");
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
    }

    [Fact]
    public async Task A_calendar_that_may_not_be_changed_refuses_every_change()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Theirs", "2027-03-02"));
        var series = Timed("s", "Repeats", "2027-03-03");
        series["recurrence"] = new JsonArray("RRULE:FREQ=DAILY;COUNT=2");
        _google.Put(FakeGoogle.Primary, series);
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        await client.AllowChangesAsync(FakeGoogle.Primary, false);
        _google.Requests.Clear();
        var items = (await client.ItemsAsync(March, April)).Items;
        Assert.Equal(3, items.Count);
        var calendarId = items[0].CalendarId;
        var change = new { calendarId, title = "Mine", startLocal = "2027-03-02T09:00", endLocal = "2027-03-02T10:00", timeZoneId = "Europe/London" };

        var responses = new List<HttpResponseMessage>
        {
            await client.PostAsync(EventsPath, change),
        };
        foreach (var item in items.DistinctBy(i => i.Id))
        {
            responses.Add(await client.PutAsync($"{EventsPath}/{item.Id}", new { change.calendarId, change.title, change.startLocal, change.endLocal, change.timeZoneId, version = item.Version }));
            responses.Add(await client.PostAsync($"{EventsPath}/{item.Id}/reschedule", new { change.startLocal, change.endLocal, change.timeZoneId, version = item.Version }));
            var scope = item.IsRecurring ? "&scope=series" : string.Empty;
            responses.Add(await client.DeleteAsync($"{EventsPath}/{item.Id}?version={item.Version}{scope}"));
        }

        foreach (var response in responses)
        {
            Assert.Equal("calendar_read_only", await response.CodeAsync(HttpStatusCode.Forbidden));
        }

        Assert.Equal(3, (await TitlesAsync(client)).Count);
        Assert.Empty(_google.Requests);
    }

    [Fact]
    public async Task Unchoosing_a_calendar_removes_its_mirror_only_and_choosing_it_again_reads_it_whole()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Theirs", "2027-03-02"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        _google.Requests.Clear();

        var unchosen = await client.SelectGoogleCalendarAsync(FakeGoogle.Primary, selected: false);

        Assert.False(unchosen.IsSelected);
        Assert.Empty(await TitlesAsync(client));
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarEvents" WHERE "OwnerId" = $1""", id));
        Assert.Empty(_google.Requests);

        await client.SelectGoogleCalendarAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        Assert.Equal(["Theirs"], await TitlesAsync(client));
    }

    [Fact]
    public async Task Choosing_needs_the_current_version_and_the_users_own_calendar()
    {
        var (client, _) = await ConnectedAsync();
        var (other, _) = await _factory.NewUserAsync();
        var calendar = (await client.GoogleCalendarsAsync())[0];
        var path = $"{GooglePath}/calendars/{calendar.CalendarId}";

        var without = await client.PutAsync(path, new { isSelected = true });
        var theirs = await other.PutAsync(path, new { isSelected = true, version = calendar.Version });
        await client.PutAsync(path, new { isSelected = true, version = calendar.Version });
        var stale = await client.PutAsync(path, new { isSelected = false, version = calendar.Version });

        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Empty(await other.GoogleCalendarsAsync());
    }

    [Fact]
    public async Task One_users_sync_and_events_are_invisible_to_another()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Private", "2027-03-02"));
        var (owner, ownerId) = await ConnectedAsync(FakeGoogle.Primary);
        var (other, otherId) = await ConnectedAsync();
        var accountId = (Guid)(await Sql.ScalarAsync("""SELECT "Id" FROM "CalendarAccounts" WHERE "OwnerId" = $1""", ownerId))!;

        // Acting as one user, another's account cannot be taken.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ActingOwner>().ActAs(otherId);
            var engine = scope.ServiceProvider.GetRequiredService<ICalendarSyncEngine>();
            Assert.Equal(SyncOutcome.Skipped, await engine.SyncAccountAsync(accountId, Ct));
        }

        await _factory.SyncAsync(ownerId);

        Assert.Equal(["Private"], await TitlesAsync(owner));
        Assert.Empty((await other.ItemsAsync(March, April)).Items);
        var item = (await owner.ItemsAsync(March, April)).Items.Single();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{EventsPath}/{item.Id}")).StatusCode);
    }

    [Fact]
    public void Acting_for_a_user_is_set_once_and_never_stands_in_for_a_requests_claims()
    {
        var acting = new ActingOwner();
        var user = Guid.NewGuid();
        acting.ActAs(user);
        Assert.Throws<InvalidOperationException>(() => acting.ActAs(Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => new ActingOwner().ActAs(Guid.Empty));

        Assert.Equal(user, new HttpContextCurrentUser(new HttpContextAccessor(), acting).UserId);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        try
        {
            // An anonymous request has no user, whatever its scope was told.
            Assert.Null(new HttpContextCurrentUser(accessor, acting).UserId);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [Fact]
    public async Task A_calendar_google_no_longer_lists_is_marked_unavailable_and_emptied()
    {
        _google.Put("work@example.test", Timed("a", "Work thing", "2027-03-02"));
        var (client, id) = await ConnectedAsync("Work");
        await _factory.SyncAsync(id);

        _google.Calendars.RemoveAll(c => c["id"]!.GetValue<string>() == "work@example.test");
        await _factory.SyncAsync(id);

        var work = (await client.GoogleCalendarsAsync()).Single(c => c.Name == "Work");
        Assert.Equal((false, "calendar_unavailable"), (work.IsAvailable, work.SyncError));
        Assert.Empty(await TitlesAsync(client));
    }

    [Fact]
    public async Task One_calendar_that_fails_does_not_stop_the_others_and_keeps_what_it_had()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Own", "2027-03-02"));
        _google.Put("work@example.test", Timed("b", "Work", "2027-03-03"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary, "Work");
        await _factory.SyncAsync(id);
        _google.Put("work@example.test", Timed("c", "Later", "2027-03-04"));
        _google.Failures.Add(("owner%40example.test/events", HttpStatusCode.InternalServerError, "{}"));

        Assert.Equal(SyncOutcome.Failed, await _factory.SyncAsync(id));

        Assert.Equal(["Later", "Own", "Work"], await TitlesAsync(client));
        var failed = (await client.GoogleCalendarsAsync()).Single(c => c.Name == FakeGoogle.Primary);
        Assert.Equal("google_unavailable", failed.SyncError);
        var status = await (await client.GetAsync(GooglePath)).ReadAsync<GoogleStatusDto>();
        Assert.Equal(("connected", "google_unavailable"), (status.State, status.LastError));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"errors":[{"reason":"rateLimitExceeded"}]}}""")]
    public async Task A_rate_limit_waits_longer_before_the_next_run(HttpStatusCode status, string body)
    {
        var (_, id) = await ConnectedAsync(FakeGoogle.Primary);
        _google.Failures.Add(("/events?", status, body));
        var before = _factory.Clock.GetUtcNow();

        Assert.Equal(SyncOutcome.Failed, await _factory.SyncAsync(id));

        var row = (await Sql.QueryAsync(
            """SELECT "NextSyncUtc", "LastErrorCode", "LeaseUntilUtc" FROM "CalendarAccounts" WHERE "OwnerId" = $1""", id)).Single();
        Assert.True((DateTime)row[0]! >= before.UtcDateTime.AddMinutes(14));
        Assert.Equal("rate_limited", row[1]);
        Assert.Null(row[2]);
    }

    [Fact]
    public async Task A_revoked_grant_asks_for_reconnection_and_keeps_what_was_read_until_then()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Kept", "2027-03-02"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        _google.Revoked = true;

        Assert.Equal(SyncOutcome.NeedsReconnection, await _factory.SyncAsync(id));
        Assert.Equal(SyncOutcome.Skipped, await _factory.SyncAsync(id));
        var status = await (await client.GetAsync(GooglePath)).ReadAsync<GoogleStatusDto>();
        Assert.Equal(("needsReconnection", "invalid_grant"), (status.State, status.LastError));
        Assert.Equal(["Kept"], await TitlesAsync(client));

        _google.Revoked = false;
        var reconnected = await client.ConnectGoogleAsync(_google);

        Assert.Equal("connected", reconnected.State);
        Assert.True((await client.GoogleCalendarsAsync()).Single(c => c.Name == FakeGoogle.Primary).IsSelected);
        Assert.Equal(SyncOutcome.Completed, await _factory.SyncAsync(id));
        Assert.Equal(["Kept"], await TitlesAsync(client));
    }

    [Fact]
    public async Task Connecting_a_different_account_after_a_revocation_keeps_nothing_of_the_old_one()
    {
        _google.Put(FakeGoogle.Primary, Timed("a", "Old", "2027-03-02"));
        var (client, id) = await ConnectedAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        _google.Revoked = true;
        await _factory.SyncAsync(id);
        _google.Revoked = false;
        _google.Calendars.Clear();
        _google.Calendars.Add(FakeGoogle.Calendar("second@example.test", "Second", "owner", primary: true));

        await client.ConnectGoogleAsync(_google);

        Assert.Equal(["Second"], (await client.GoogleCalendarsAsync()).Select(c => c.Name));
        Assert.Empty(await TitlesAsync(client));
    }

    [Fact]
    public async Task A_run_that_is_already_under_way_is_not_joined()
    {
        var (_, id) = await ConnectedAsync(FakeGoogle.Primary);
        await Sql.ExecuteAsync(
            """UPDATE "CalendarAccounts" SET "LeaseUntilUtc" = now() + interval '1 minute' WHERE "OwnerId" = $1""", id);
        _google.Requests.Clear();

        Assert.Equal(SyncOutcome.Skipped, await _factory.SyncAsync(id));
        Assert.Empty(_google.Requests);
    }
}
