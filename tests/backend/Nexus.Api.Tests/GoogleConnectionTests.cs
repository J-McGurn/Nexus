using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;
using Nexus.Application.Calendars.Google;
using static Nexus.Api.Tests.Support.GoogleRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Connecting a Google account: OAuth with PKCE, the state cookie, and everything that must be refused.</summary>
public sealed class GoogleConnectionTests : IAsyncDisposable
{
    private readonly FakeGoogle _google = new();
    private readonly NexusApiFactory _factory;

    public GoogleConnectionTests() => _factory = GoogleRequests.Factory(_google);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<long> AccountsAsync(Guid owner) =>
        (long)(await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarAccounts" WHERE "OwnerId" = $1""", owner))!;

    [Fact]
    public async Task Without_configuration_google_is_said_to_be_unavailable()
    {
        await using var plain = new NexusApiFactory(TestDatabase.ConnectionString);
        var (client, _) = await plain.NewUserAsync();

        var status = await (await client.GetAsync(GooglePath)).ReadAsync<GoogleStatusDto>();

        Assert.Equal((false, "none"), (status.Configured, status.State));
        var start = await client.PostAsync($"{GooglePath}/authorisations");
        Assert.Equal("google_not_configured", await start.CodeAsync(HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Starting_asks_for_two_scopes_with_pkce_and_binds_the_browser_with_a_lax_cookie()
    {
        var (client, id) = await _factory.NewUserAsync();

        var response = await client.PostAsync($"{GooglePath}/authorisations");
        var url = (await response.ReadAsync<AuthorisationDto>()).AuthorisationUrl;
        var (state, parameters) = _google.Consent(url);

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url, StringComparison.Ordinal);
        Assert.Equal(
            "https://www.googleapis.com/auth/calendar.calendarlist.readonly https://www.googleapis.com/auth/calendar.events",
            parameters["scope"]);
        Assert.Equal(("code", "offline", "consent", "S256"), (parameters["response_type"], parameters["access_type"], parameters["prompt"], parameters["code_challenge_method"]));
        Assert.Equal("test-client-id", parameters["client_id"]);
        Assert.DoesNotContain("test-client-secret", url, StringComparison.Ordinal);

        var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith("Nexus.CalendarAuth=", StringComparison.Ordinal));
        Assert.StartsWith($"Nexus.CalendarAuth={state};", cookie, StringComparison.Ordinal);
        foreach (var attribute in new[] { "httponly", "secure", "samesite=lax", "path=/api/v1/calendar/google", "max-age=600" })
        {
            Assert.Contains(attribute, cookie, StringComparison.OrdinalIgnoreCase);
        }

        // Only a hash of the state is stored, and the verifier is encrypted.
        var row = (await Sql.QueryAsync("""SELECT "StateHash", "CodeVerifierCiphertext" FROM "CalendarAuthorisations" WHERE "OwnerId" = $1""", id)).Single();
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(state)), (byte[])row[0]!);
        Assert.NotEmpty((byte[])row[1]!);
    }

    [Theory]
    [InlineData("?code=abc&state=xyz", "/calendar/settings#google=callback&code=abc&state=xyz")]
    [InlineData("?error=access_denied&state=xyz", "/calendar/settings#google=denied")]
    [InlineData("?code=abc", "/calendar/settings#google=failed")]
    public async Task The_callback_needs_no_session_saves_nothing_and_passes_on_to_the_settings_page(string query, string location)
    {
        using var anonymous = _factory.CreateTestClient();

        var response = await anonymous.GetAsync($"{GooglePath}/callback{query}");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Empty(_google.Requests);
    }

    [Fact]
    public async Task A_finished_connection_stores_the_token_encrypted_and_lists_the_calendars_unchosen()
    {
        var (client, id) = await _factory.NewUserAsync();

        var status = await client.ConnectGoogleAsync(_google);

        Assert.Equal((true, "connected", FakeGoogle.Primary), (status.Configured, status.State, status.AccountLabel));
        Assert.Contains(client.LastSetCookies, c => c.StartsWith("Nexus.CalendarAuth=;", StringComparison.Ordinal));
        var stored = (byte[])(await Sql.ScalarAsync("""SELECT "RefreshTokenCiphertext" FROM "CalendarAccounts" WHERE "OwnerId" = $1""", id))!;
        Assert.DoesNotContain("refresh", Encoding.UTF8.GetString(stored), StringComparison.Ordinal);
        var calendars = await Sql.QueryAsync(
            """SELECT "Name", "AccessRole", "IsSelected", "CanModify" FROM "Calendars" WHERE "OwnerId" = $1 AND "Kind" = 'Google' ORDER BY "SortOrder" """,
            id);
        Assert.Equal(
            ["owner@example.test owner False True", "Work writer False True", "Holidays reader False False"],
            calendars.Select(c => string.Join(' ', c)));
    }

    [Fact]
    public async Task A_state_that_does_not_belong_to_this_browser_user_and_moment_connects_nothing()
    {
        var (client, id) = await _factory.NewUserAsync();
        var (other, otherId) = await _factory.NewUserAsync();
        async Task RefusedAsync(HttpResponseMessage response) =>
            Assert.Equal("google_authorisation_failed", await response.CodeAsync(HttpStatusCode.BadRequest));

        var state = await client.StartAuthorisationAsync(_google);
        // A state that is not the cookie's.
        await RefusedAsync(await client.CompleteAsync("another-state"));

        // Another signed-in user, even with the cookie: the attempt is not theirs.
        other.SetCookie("Nexus.CalendarAuth", state);
        await RefusedAsync(await other.CompleteAsync(state));

        // Without the cookie.
        state = await client.StartAuthorisationAsync(_google);
        client.RemoveCookie("Nexus.CalendarAuth");
        await RefusedAsync(await client.CompleteAsync(state));

        // Too late.
        state = await client.StartAuthorisationAsync(_google);
        _factory.Clock.Advance(TimeSpan.FromMinutes(11));
        await RefusedAsync(await client.CompleteAsync(state));

        // A code Google does not accept, and then the same state again: it can be used once.
        state = await client.StartAuthorisationAsync(_google);
        await RefusedAsync(await client.CompleteAsync(state, "wrong-code"));
        client.SetCookie("Nexus.CalendarAuth", state);
        await RefusedAsync(await client.CompleteAsync(state));

        Assert.Equal(0L, await AccountsAsync(id));
        Assert.Equal(0L, await AccountsAsync(otherId));
    }

    [Fact]
    public async Task A_grant_of_only_one_scope_is_refused_revoked_and_not_kept()
    {
        var (client, id) = await _factory.NewUserAsync();
        _google.Granted = [GoogleScopes.Events];

        var response = await client.CompleteAsync(await client.StartAuthorisationAsync(_google));

        Assert.Equal("google_scope_missing", await response.CodeAsync(HttpStatusCode.BadRequest));
        Assert.Contains(_google.Requests, r => r.Url.StartsWith("https://oauth2.googleapis.com/revoke", StringComparison.Ordinal));
        Assert.Equal(0L, await AccountsAsync(id));
    }

    [Fact]
    public async Task A_second_account_cannot_be_started_while_one_is_connected()
    {
        var (client, _) = await _factory.NewUserAsync();
        await client.ConnectGoogleAsync(_google);

        var response = await client.PostAsync($"{GooglePath}/authorisations");

        Assert.Equal("google_account_limit", await response.CodeAsync(HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task One_users_connection_is_invisible_to_another()
    {
        var (owner, _) = await _factory.NewUserAsync();
        var (other, _) = await _factory.NewUserAsync();
        await owner.ConnectGoogleAsync(_google);

        var status = await (await other.GetAsync(GooglePath)).ReadAsync<GoogleStatusDto>();

        Assert.Equal(("none", null), (status.State, status.AccountLabel));
        Assert.DoesNotContain(await other.CalendarsAsync(), c => c.Kind == "google");
    }

    [Fact]
    public async Task No_log_holds_a_code_a_state_a_token_or_an_address()
    {
        var logs = new CapturingLoggerProvider();
        var google = new FakeGoogle();
        await using var factory = GoogleRequests.Factory(
            google, services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)));
        var (client, _) = await factory.NewUserAsync();

        var state = await client.StartAuthorisationAsync(google);
        using var anonymous = factory.CreateTestClient();
        await anonymous.GetAsync($"{GooglePath}/callback?code={FakeGoogle.Code}&state={state}");
        await client.CompleteAsync(state);

        var text = string.Join('\n', logs.Entries
            // The server's own request log is Information for the hosting category, which the application keeps at Warning.
            .Where(e => !e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            .Select(e => $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));
        Assert.Contains("A Google account was connected.", text);
        foreach (var secret in new[] { FakeGoogle.Code, state, google.RefreshToken, google.AccessToken, "example.test/events", "owner%40example" })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }
}
