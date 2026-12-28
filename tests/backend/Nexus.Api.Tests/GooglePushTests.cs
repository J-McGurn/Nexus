using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Api.Calendars;
using Nexus.Api.Security;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.GoogleRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Google's notifications of change: off by default, one channel for each chosen calendar, and the endpoint.</summary>
public sealed class GooglePushTests : IAsyncDisposable
{
    private const string Address = "https://nexus.example.test/api/v1/calendar/google/notifications";
    private const string Path = $"{GooglePath}/notifications";
    private const string Mine = FakeGoogle.Primary;

    private readonly FakeGoogle _google = new();
    private readonly NexusApiFactory _factory;

    public GooglePushTests()
    {
        _factory = Pushing(_google);
        _google.Now = () => _factory.Clock.GetUtcNow();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static NexusApiFactory Pushing(FakeGoogle google, Action<IServiceCollection>? configure = null)
    {
        var factory = GoogleRequests.Factory(google, configure);
        factory.Settings["Calendar:Push:Enabled"] = "true";
        factory.Settings["Calendar:Push:NotificationUrl"] = Address;
        return factory;
    }

    private async Task<(TestClient Client, Guid Id)> ConnectedAsync(params string[] calendars)
    {
        var (client, id) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);
        foreach (var name in calendars)
        {
            await client.SelectGoogleCalendarAsync(name);
        }

        await _factory.SyncAsync(id);
        return (client, id);
    }

    private async Task<HttpStatusCode> NotifyAsync(string? channel, string? token, string state = "exists")
    {
        // As Google calls: no cookie, no antiforgery token, no body.
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        if (channel is not null)
        {
            request.Headers.Add("X-Goog-Channel-ID", channel);
        }

        if (token is not null)
        {
            request.Headers.Add("X-Goog-Channel-Token", token);
        }

        request.Headers.Add("X-Goog-Resource-State", state);
        using var response = await http.SendAsync(request, Ct);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        return response.StatusCode;
    }

    private static async Task<DateTime> DueAsync(Guid owner) =>
        (DateTime)(await Sql.ScalarAsync("""SELECT "NextSyncUtc" FROM "CalendarAccounts" WHERE "OwnerId" = $1""", owner))!;

    private Task ApplyNotificationsAsync() =>
        _factory.Services.GetRequiredService<CalendarSyncRunner>().ApplyNotificationsAsync(Ct);

    [Fact]
    public async Task Without_push_no_channel_is_asked_for_and_there_is_no_endpoint()
    {
        var google = new FakeGoogle();
        await using var factory = GoogleRequests.Factory(google);
        var (client, id) = await factory.NewUserAsync();
        await client.ConnectGoogleAsync(google);
        await client.SelectGoogleCalendarAsync(Mine);
        await factory.SyncAsync(id);

        Assert.Empty(google.Channels);
        Assert.DoesNotContain(google.Requests, r => r.Url.Contains("/watch", StringComparison.Ordinal));
        Assert.DoesNotContain(
            factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            e => e.RoutePattern.RawText!.EndsWith("/notifications", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Push_needs_an_https_address()
    {
        var factory = GoogleRequests.Factory(new FakeGoogle());
        factory.Settings["Calendar:Push:Enabled"] = "true";
        factory.Settings["Calendar:Push:NotificationUrl"] = "http://nexus.example.test/notifications";
        await using (factory)
        {
            Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        }
    }

    [Fact]
    public async Task Each_chosen_calendar_gets_one_channel_whose_secret_is_stored_only_as_a_hash()
    {
        var (_, id) = await ConnectedAsync(Mine, "Work");
        await _factory.SyncAsync(id);

        Assert.Equal([Mine, "work@example.test"], _google.Channels.Values.Select(c => c.Calendar).Order(StringComparer.Ordinal));
        Assert.All(_google.Channels.Values, channel => Assert.Equal(Address, channel.Address));
        var stored = await Sql.QueryAsync(
            """SELECT "ChannelId", "ChannelTokenHash" FROM "ExternalCalendarSyncStates" WHERE "OwnerId" = $1""", id);
        Assert.Equal(2, stored.Count);
        foreach (var row in stored)
        {
            var token = _google.Channels[(string)row[0]!].Token;
            Assert.Equal(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)), (byte[])row[1]!);
        }
    }

    [Fact]
    public async Task A_channel_is_replaced_in_its_last_day_and_only_then_is_the_old_one_stopped()
    {
        var (_, id) = await ConnectedAsync(Mine);
        var first = Assert.Single(_google.Channels.Keys);

        _factory.Clock.Advance(TimeSpan.FromDays(5));
        await _factory.SyncAsync(id);
        Assert.Equal(first, Assert.Single(_google.Channels.Keys));

        _factory.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromHours(1));
        _google.Requests.Clear();
        await _factory.SyncAsync(id);

        var second = Assert.Single(_google.Channels.Keys);
        Assert.NotEqual(first, second);
        var calls = _google.Requests
            .Where(r => r.Url.Contains("/watch", StringComparison.Ordinal) || r.Url.EndsWith("/channels/stop", StringComparison.Ordinal))
            .Select(r => r.Url.EndsWith("/channels/stop", StringComparison.Ordinal) ? "stop" : "watch");
        Assert.Equal(["watch", "stop"], calls);
    }

    [Fact]
    public async Task A_channel_that_ran_out_is_replaced_and_everything_is_read_again()
    {
        var (_, id) = await ConnectedAsync(Mine);
        _factory.Clock.Advance(TimeSpan.FromDays(8));

        await _factory.SyncAsync(id);

        Assert.Null(await Sql.ScalarAsync("""SELECT "SyncToken" FROM "ExternalCalendarSyncStates" WHERE "OwnerId" = $1""", id) as string);
    }

    [Fact]
    public async Task A_calendar_that_cannot_be_watched_is_asked_about_once_a_day_and_still_read()
    {
        _google.Unwatchable.Add(Mine);
        _google.Put(Mine, FakeGoogle.Timed("a", "Read anyway", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"));
        var (client, id) = await ConnectedAsync(Mine);
        _google.Requests.Clear();

        await _factory.SyncAsync(id);

        Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/watch", StringComparison.Ordinal));
        Assert.Contains((await client.ItemsAsync("2027-03-01T00:00:00Z", "2027-04-01T00:00:00Z")).Items, i => i.Title == "Read anyway");
        _factory.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        await _factory.SyncAsync(id);
        Assert.Contains(_google.Requests, r => r.Url.Contains("/watch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unchoosing_a_calendar_stops_its_channel_and_disconnecting_stops_the_rest_first()
    {
        var (client, id) = await ConnectedAsync(Mine, "Work");

        await client.SelectGoogleCalendarAsync("Work", selected: false);
        await _factory.SyncAsync(id);
        Assert.Equal(Mine, Assert.Single(_google.Channels.Values).Calendar);

        _google.Requests.Clear();
        await client.PostAsync($"{GooglePath}/disconnect", new { confirm = true });

        Assert.Empty(_google.Channels);
        var order = _google.Requests.Select(r => r.Url).Where(u => u.EndsWith("/stop", StringComparison.Ordinal) || u.EndsWith("/revoke", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, order.Count);
        Assert.EndsWith("/channels/stop", order[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_notification_makes_only_its_own_account_due_and_the_first_one_of_a_channel_does_not()
    {
        var (_, id) = await ConnectedAsync(Mine);
        var (channel, (_, token, _, _)) = _google.Channels.Single();
        var (other, otherId) = await _factory.NewUserAsync();
        await other.ConnectGoogleAsync(_google);
        await _factory.SyncAsync(otherId);
        var due = await DueAsync(id);
        var otherDue = await DueAsync(otherId);

        Assert.Equal(HttpStatusCode.OK, await NotifyAsync(channel, token, "sync"));
        await ApplyNotificationsAsync();
        Assert.Equal(due, await DueAsync(id));

        Assert.Equal(HttpStatusCode.OK, await NotifyAsync(channel, token));
        await ApplyNotificationsAsync();

        Assert.True(await DueAsync(id) < due);
        Assert.Equal(otherDue, await DueAsync(otherId));
    }

    [Fact]
    public async Task A_notification_that_does_not_match_a_channel_and_its_secret_is_refused_without_detail()
    {
        var (_, id) = await ConnectedAsync(Mine);
        var (channel, (_, token, _, _)) = _google.Channels.Single();
        var due = await DueAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, await NotifyAsync(channel, "wrong-secret"));
        Assert.Equal(HttpStatusCode.NotFound, await NotifyAsync("unknown", token));
        Assert.Equal(HttpStatusCode.NotFound, await NotifyAsync(channel, null));
        Assert.Equal(HttpStatusCode.NotFound, await NotifyAsync(null, token));
        Assert.Equal(HttpStatusCode.NotFound, await NotifyAsync(channel, new string('a', 257)));
        await ApplyNotificationsAsync();

        Assert.Equal(due, await DueAsync(id));
    }

    [Fact]
    public async Task The_worker_reads_what_a_notification_announces()
    {
        var google = new FakeGoogle();
        await using var factory = Pushing(google);
        factory.Settings["Calendar:Sync:Enabled"] = "true";
        factory.Settings["Calendar:Sync:PollInterval"] = "00:00:00.200";
        var (client, _) = await factory.NewUserAsync();
        await client.ConnectGoogleAsync(google);
        await client.SelectGoogleCalendarAsync(Mine);
        async Task WaitForAsync(Func<Task<bool>> met)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!await met() && DateTime.UtcNow < deadline)
            {
                await Task.Delay(200, Ct);
            }
        }

        await WaitForAsync(() => Task.FromResult(google.Channels.Count == 1));
        var (channel, (_, token, _, _)) = google.Channels.Single();
        // Not due again for five minutes, so only the notification can bring this in.
        google.Put(Mine, FakeGoogle.Timed("a", "Announced", "2027-03-02T09:00:00Z", "2027-03-02T10:00:00Z"));
        using var http = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.Add("X-Goog-Channel-ID", channel);
        request.Headers.Add("X-Goog-Channel-Token", token);
        request.Headers.Add("X-Goog-Resource-State", "exists");
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(request, Ct)).StatusCode);

        async Task<bool> ShownAsync() =>
            (await client.ItemsAsync("2027-03-01T00:00:00Z", "2027-04-01T00:00:00Z")).Items.Any(i => i.Title == "Announced");
        await WaitForAsync(ShownAsync);

        Assert.True(await ShownAsync());
    }

    [Fact]
    public async Task The_notification_endpoint_is_the_only_one_without_antiforgery_and_logs_no_secret()
    {
        var google = new FakeGoogle();
        var logs = new CapturingLoggerProvider();
        await using var factory = Pushing(
            google, services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)));
        var (client, id) = await factory.NewUserAsync();
        await client.ConnectGoogleAsync(google);
        await client.SelectGoogleCalendarAsync(Mine);
        await factory.SyncAsync(id);
        var token = google.Channels.Single().Value.Token;

        var exempt = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AntiforgeryExemption>() is not null)
            .Select(e => e.RoutePattern.RawText);
        Assert.Equal([Path], exempt);
        var text = string.Join('\n', logs.Entries
            .Where(e => !e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            .Select(e => $"{e.Message}\n{e.Exception}"));
        Assert.DoesNotContain(token, text, StringComparison.Ordinal);
    }
}
