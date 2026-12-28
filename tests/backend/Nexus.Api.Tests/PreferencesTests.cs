using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Nexus.Api.Tests.Support;
using Nexus.Application.Ownership;
using Nexus.Application.Preferences;
using Nexus.Domain.Preferences;

using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

public sealed class PreferencesTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Preferences(string Theme, string Accent, bool IsSaved);

    private sealed record WithTimeZone(string Theme, string Accent, bool IsSaved, string? TimeZoneId);

    private static async Task<Preferences> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Preferences>(Ct))!;

    private static async Task<int> RowCountAsync(Guid owner)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT count(*) FROM "UserPreferences" WHERE "OwnerId" = @id""", connection);
        command.Parameters.AddWithValue("id", owner);
        return (int)(long)(await command.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task A_time_zone_is_saved_by_its_iana_name_and_kept_when_a_later_save_leaves_it_out()
    {
        var (client, _) = await _factory.NewUserAsync();
        const string path = "/api/v1/me/preferences";

        Assert.Null((await (await client.GetAsync(path)).ReadAsync<WithTimeZone>()).TimeZoneId);

        var first = await (await client.PutAsync(path, new { theme = "dark", accent = "blue", timeZoneId = "Europe/London" }))
            .ReadAsync<WithTimeZone>();
        Assert.Equal("Europe/London", first.TimeZoneId);

        // A change of appearance never clears the zone.
        var appearance = await (await client.PutAsync(path, new { theme = "light", accent = "teal" })).ReadAsync<WithTimeZone>();
        Assert.Equal(new WithTimeZone("light", "teal", true, "Europe/London"), appearance);
        Assert.Equal(appearance, await (await client.GetAsync(path)).ReadAsync<WithTimeZone>());

        var changed = await (await client.PutAsync(path, new { theme = "light", accent = "teal", timeZoneId = "Asia/Kolkata" }))
            .ReadAsync<WithTimeZone>();
        Assert.Equal("Asia/Kolkata", changed.TimeZoneId);
    }

    [Theory]
    [InlineData("Nowhere/City")]
    [InlineData("europe/london")]
    [InlineData("GMT Standard Time")]
    [InlineData("+01:00")]
    [InlineData("")]
    public async Task A_time_zone_that_is_not_an_iana_name_is_refused_and_changes_nothing(string timeZoneId)
    {
        var (client, id) = await _factory.NewUserAsync();

        var response = await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "blue", timeZoneId });

        var problem = await response.ReadAsync<System.Text.Json.JsonElement>(HttpStatusCode.BadRequest);
        Assert.Equal("invalid_time_zone", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("timeZoneId", out _));
        Assert.Equal(0, await RowCountAsync(id));
    }

    [Fact]
    public async Task Preferences_require_authentication()
    {
        using var client = _factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me/preferences")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "rose" })).StatusCode);
    }

    [Fact]
    public async Task A_new_account_gets_the_defaults_marked_as_not_saved_and_reading_creates_nothing()
    {
        using var client = _factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();

        var preferences = await ReadAsync(await client.GetAsync("/api/v1/me/preferences"));

        Assert.Equal(new Preferences("system", "blue", false), preferences);
        Assert.Equal(0, await RowCountAsync(id));
    }

    [Fact]
    public async Task Saved_preferences_are_returned_and_persist_across_sessions_and_devices()
    {
        using var first = _factory.CreateTestClient();
        var (id, email) = await first.RegisterNewUserAsync();

        var put = await first.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "violet" });

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(new Preferences("dark", "violet", true), await ReadAsync(put));
        await first.SignOutAsync();

        using var otherDevice = _factory.CreateTestClient();
        await otherDevice.SignInAsync(email);
        Assert.Equal(new Preferences("dark", "violet", true), await ReadAsync(await otherDevice.GetAsync("/api/v1/me/preferences")));
        Assert.Equal(1, await RowCountAsync(id));
    }

    [Theory]
    [InlineData("system", "blue")]
    [InlineData("light", "teal")]
    [InlineData("dark", "violet")]
    [InlineData("system", "rose")]
    public async Task Every_allowed_combination_is_accepted(string theme, string accent)
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        var response = await client.PutAsync("/api/v1/me/preferences", new { theme, accent });

        Assert.Equal(new Preferences(theme, accent, true), await ReadAsync(response));
    }

    [Theory]
    [InlineData("sepia", "blue", "theme")]
    [InlineData("Dark", "blue", "theme")]
    [InlineData("", "blue", "theme")]
    [InlineData("1", "blue", "theme")]
    [InlineData("dark", "green", "accent")]
    [InlineData("dark", "Blue", "accent")]
    [InlineData("dark", "0", "accent")]
    [InlineData("dark", null, "accent")]
    [InlineData(null, "blue", "theme")]
    public async Task A_value_that_is_not_allowed_is_a_validation_problem_and_changes_nothing(string? theme, string? accent, string field)
    {
        using var client = _factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();

        var response = await client.PutAsync("/api/v1/me/preferences", new { theme, accent });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _));
        Assert.Equal(0, await RowCountAsync(id));
    }

    [Fact]
    public async Task A_numeric_enum_value_is_not_accepted()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        var response = await client.PutAsync("/api/v1/me/preferences", new { theme = 2, accent = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Repeating_the_same_request_has_the_same_result_and_one_row()
    {
        using var client = _factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(new Preferences("light", "teal", true), await ReadAsync(await client.PutAsync("/api/v1/me/preferences", new { theme = "light", accent = "teal" })));
        }

        Assert.Equal(1, await RowCountAsync(id));
    }

    [Fact]
    public async Task Later_updates_replace_earlier_ones()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        await client.PutAsync("/api/v1/me/preferences", new { theme = "light", accent = "teal" });
        await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "rose" });

        Assert.Equal(new Preferences("dark", "rose", true), await ReadAsync(await client.GetAsync("/api/v1/me/preferences")));
    }

    [Fact]
    public async Task Concurrent_first_saves_all_succeed_and_leave_one_row()
    {
        using var client = _factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();
        var accents = new[] { "blue", "teal", "violet", "rose" };

        // Each request has its own client state, as separate tabs would.
        var clients = Enumerable.Range(0, 12).Select(_ => client.CopyCookiesTo(_factory.CreateTestClient())).ToList();
        try
        {
            await Task.WhenAll(clients.Select(c => c.FetchTokenAsync()));
            var responses = await Task.WhenAll(clients.Select((c, i) =>
                c.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = accents[i % accents.Length] })));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }

        Assert.Equal(1, await RowCountAsync(id));
        Assert.Contains((await ReadAsync(await client.GetAsync("/api/v1/me/preferences"))).Accent, accents);
    }

    [Fact]
    public async Task One_users_preferences_are_never_visible_to_or_changed_by_another()
    {
        using var a = _factory.CreateTestClient();
        using var b = _factory.CreateTestClient();
        var (aId, _) = await a.RegisterNewUserAsync();
        var (bId, _) = await b.RegisterNewUserAsync();
        await a.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "violet" });

        Assert.Equal(new Preferences("system", "blue", false), await ReadAsync(await b.GetAsync("/api/v1/me/preferences")));

        await b.PutAsync("/api/v1/me/preferences", new { theme = "light", accent = "rose" });

        Assert.Equal(new Preferences("dark", "violet", true), await ReadAsync(await a.GetAsync("/api/v1/me/preferences")));
        Assert.Equal(new Preferences("light", "rose", true), await ReadAsync(await b.GetAsync("/api/v1/me/preferences")));
        Assert.Equal(1, await RowCountAsync(aId));
        Assert.Equal(1, await RowCountAsync(bId));
    }

    [Fact]
    public async Task An_owner_or_user_identifier_in_the_request_is_not_read()
    {
        using var a = _factory.CreateTestClient();
        using var b = _factory.CreateTestClient();
        var (aId, _) = await a.RegisterNewUserAsync();
        var (bId, _) = await b.RegisterNewUserAsync();
        await a.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "violet" });

        var response = await b.PutAsync("/api/v1/me/preferences", new { theme = "light", accent = "rose", ownerId = aId, userId = aId, id = aId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Preferences("dark", "violet", true), await ReadAsync(await a.GetAsync("/api/v1/me/preferences")));
        Assert.Equal(new Preferences("light", "rose", true), await ReadAsync(await b.GetAsync("/api/v1/me/preferences")));
        Assert.Equal(1, await RowCountAsync(bId));
    }

    [Fact]
    public async Task The_preferences_have_no_route_that_names_a_user()
    {
        using var a = _factory.CreateTestClient();
        var (aId, _) = await a.RegisterNewUserAsync();
        using var b = _factory.CreateTestClient();
        await b.RegisterNewUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/users/{aId}/preferences")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/me/preferences/{aId}")).StatusCode);
    }

    [Fact]
    public async Task The_service_fails_without_an_authenticated_user()
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IUserPreferencesService>();

        await Assert.ThrowsAsync<NoCurrentUserException>(() => service.GetAsync(Ct));
        await Assert.ThrowsAsync<NoCurrentUserException>(() => service.SaveAsync(ThemePreference.Dark, AccentPreference.Teal, null, Ct));
    }
}
