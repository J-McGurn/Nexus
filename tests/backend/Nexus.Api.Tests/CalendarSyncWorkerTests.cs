using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Calendars;
using Nexus.Api.Tests.Support;
using Nexus.Application.Calendars.Google;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.GoogleRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>What runs without a request, and leaving Google: due accounts, sync now, the worker and disconnect.</summary>
public sealed class CalendarSyncWorkerTests : IAsyncDisposable
{
    private readonly FakeGoogle _google = new();
    private readonly NexusApiFactory _factory;

    public CalendarSyncWorkerTests() => _factory = GoogleRequests.Factory(_google);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<List<DueCalendarAccount>> DueAsync(NexusApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return [.. await scope.ServiceProvider.GetRequiredService<IDueCalendarAccounts>().ListAsync(10_000, Ct)];
    }

    private static Task<object?> CountAsync(string table, Guid owner) =>
        Sql.ScalarAsync($"""SELECT count(*) FROM "{table}" WHERE "OwnerId" = $1""", owner);

    private static async Task<List<string>> TitlesAsync(TestClient client) =>
        [.. (await client.ItemsAsync("2027-03-01T00:00:00Z", "2027-04-01T00:00:00Z")).Items.Select(i => i.Title)];

    [Fact]
    public async Task A_new_connection_is_due_at_once_and_after_a_run_in_five_minutes()
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        var due = Assert.Single(await DueAsync(_factory), a => a.OwnerId == id);

        var outcome = await _factory.Services.GetRequiredService<CalendarSyncRunner>().RunAccountAsync(due, Ct);

        Assert.Equal(SyncOutcome.Completed, outcome);
        Assert.DoesNotContain(await DueAsync(_factory), a => a.OwnerId == id);
        _factory.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Contains(await DueAsync(_factory), a => a.OwnerId == id);
    }

    [Fact]
    public async Task An_account_that_is_leased_or_needs_reconnection_is_not_due_and_an_expired_lease_is()
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);

        await Sql.ExecuteAsync("""UPDATE "CalendarAccounts" SET "LeaseUntilUtc" = now() + interval '1 minute' WHERE "OwnerId" = $1""", id);
        Assert.DoesNotContain(await DueAsync(_factory), a => a.OwnerId == id);
        await Sql.ExecuteAsync("""UPDATE "CalendarAccounts" SET "LeaseUntilUtc" = now() - interval '1 minute' WHERE "OwnerId" = $1""", id);
        Assert.Contains(await DueAsync(_factory), a => a.OwnerId == id);
        await Sql.ExecuteAsync("""UPDATE "CalendarAccounts" SET "Status" = 'NeedsReconnection' WHERE "OwnerId" = $1""", id);
        Assert.DoesNotContain(await DueAsync(_factory), a => a.OwnerId == id);
    }

    [Fact]
    public async Task Sync_now_makes_the_account_due_and_is_allowed_once_a_minute_for_each_user()
    {
        var (client, id) = await _factory.NewUserAsync();
        var (other, _) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        await _factory.SyncAsync(id);

        var first = await client.PostAsync($"{GooglePath}/sync");
        var second = await client.PostAsync($"{GooglePath}/sync");
        var theirs = await other.PostAsync($"{GooglePath}/sync");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal("rate_limited", await second.CodeAsync(HttpStatusCode.TooManyRequests));
        // Another user has their own allowance, and no account to sync.
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
        Assert.Contains(await DueAsync(_factory), a => a.OwnerId == id);
    }

    [Fact]
    public async Task Sync_now_says_when_google_has_to_be_connected_again()
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        await Sql.ExecuteAsync("""UPDATE "CalendarAccounts" SET "Status" = 'NeedsReconnection' WHERE "OwnerId" = $1""", id);

        var response = await client.PostAsync($"{GooglePath}/sync");

        Assert.Equal("google_reauthorisation_required", await response.CodeAsync(HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task The_worker_reads_a_chosen_calendar_without_being_asked_again()
    {
        var google = new FakeGoogle();
        google.Put(FakeGoogle.Primary, FakeGoogle.Timed("a", "Arrived", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"));
        await using var factory = GoogleRequests.Factory(google);
        factory.Settings["Calendar:Sync:Enabled"] = "true";
        factory.Settings["Calendar:Sync:PollInterval"] = "00:00:00.200";
        var (client, _) = await factory.NewUserAsync();
        await client.ConnectGoogleAsync(google);

        await client.SelectGoogleCalendarAsync(FakeGoogle.Primary);

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!(await TitlesAsync(client)).Contains("Arrived") && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200, Ct);
        }

        Assert.Equal(["Arrived"], await TitlesAsync(client));
    }

    [Fact]
    public async Task Disconnecting_revokes_the_grant_and_removes_what_came_from_google_and_nothing_else()
    {
        _google.Put(FakeGoogle.Primary, FakeGoogle.Timed("a", "Theirs", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"));
        var (client, id) = await _factory.NewUserAsync();
        await client.CreateTimedEventAsync(await client.PersonalCalendarAsync(), "Mine", "2027-03-03T09:00", "2027-03-03T10:00");
        await client.ConnectGoogleAsync(_google);
        await client.SelectGoogleCalendarAsync(FakeGoogle.Primary);
        await _factory.SyncAsync(id);
        _google.Requests.Clear();

        var unconfirmed = await client.PostAsync($"{GooglePath}/disconnect", new { confirm = false });
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        var status = await (await client.PostAsync($"{GooglePath}/disconnect", new { confirm = true })).ReadAsync<GoogleStatusDto>();

        Assert.Equal(("none", null), (status.State, status.AccountLabel));
        var request = Assert.Single(_google.Requests);
        Assert.StartsWith("https://oauth2.googleapis.com/revoke", request.Url, StringComparison.Ordinal);
        Assert.Equal($"token={_google.RefreshToken}", request.Body);
        Assert.Equal(["Mine"], await TitlesAsync(client));
        Assert.DoesNotContain(await client.CalendarsAsync(), c => c.Kind == "google");
        foreach (var table in new[] { "CalendarAccounts", "CalendarAuthorisations", "ExternalCalendarSyncStates" })
        {
            Assert.Equal(0L, await CountAsync(table, id));
        }

        Assert.Equal(1L, await CountAsync("CalendarEvents", id));
    }

    [Fact]
    public async Task Disconnecting_goes_ahead_when_google_cannot_be_reached_and_touches_no_one_else()
    {
        var (client, id) = await _factory.NewUserAsync();
        var (other, otherId) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        await other.ConnectGoogleAsync(_google);
        _google.Failures.Add(("/revoke", HttpStatusCode.ServiceUnavailable, "{}"));

        var response = await client.PostAsync($"{GooglePath}/disconnect", new { confirm = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0L, await CountAsync("CalendarAccounts", id));
        Assert.Equal(1L, await CountAsync("CalendarAccounts", otherId));
        var again = await client.PostAsync($"{GooglePath}/disconnect", new { confirm = true });
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }
}
