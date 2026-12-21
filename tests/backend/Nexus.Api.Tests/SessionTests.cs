using System.Net;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>
/// Session lifetime and cookie attributes, using the real Identity cookie scheme, the real
/// stores and a clock that the tests move.
/// </summary>
public sealed class SessionTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpStatusCode> MeAsync(TestClient client) => (await client.GetAsync("/api/v1/me")).StatusCode;

    [Fact]
    public async Task Activity_after_eight_days_renews_the_cookie_and_keeps_the_session()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        _factory.Clock.Advance(TimeSpan.FromDays(8));

        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        Assert.Contains(client.LastSetCookies, c => c.StartsWith("Nexus.Auth=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_session_that_is_idle_for_more_than_fourteen_days_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        _factory.Clock.Advance(TimeSpan.FromDays(13));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        _factory.Clock.Advance(TimeSpan.FromDays(14) + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task A_session_that_is_active_stays_valid_until_day_thirty_and_is_rejected_after_it_with_the_cookie_cleared()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        // Active every eight days, so the sliding expiry keeps renewing the cookie.
        for (var day = 8; day <= 24; day += 8)
        {
            _factory.Clock.Advance(TimeSpan.FromDays(8));
            Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        }

        _factory.Clock.Advance(TimeSpan.FromDays(5));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client)); // day 29

        _factory.Clock.Advance(TimeSpan.FromDays(2));
        var response = await client.GetAsync("/api/v1/me"); // day 31

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(client.LastSetCookies, c => c.StartsWith("Nexus.Auth=;", StringComparison.Ordinal) && c.Contains("expires=Thu, 01 Jan 1970", StringComparison.Ordinal));
        Assert.DoesNotContain("Nexus.Auth", client.Cookies.Keys);
    }

    [Fact]
    public async Task The_absolute_limit_is_not_extended_by_renewal()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        // Renewed on day 12, so the renewed cookie itself would be good until day 26 of sliding... and renewed again on day 24.
        _factory.Clock.Advance(TimeSpan.FromDays(12));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        _factory.Clock.Advance(TimeSpan.FromDays(12));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        _factory.Clock.Advance(TimeSpan.FromDays(7));

        // Day 31: the cookie's own expiry is on day 38, and the absolute limit still ends the session.
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task A_cookie_without_a_session_start_time_is_rejected_and_cleared()
    {
        using var registering = _factory.CreateTestClient();
        var (id, _) = await registering.RegisterNewUserAsync();

        // A sign-in path that bypasses SessionSignIn, as a future one might by mistake.
        using var client = _factory.CreateTestClient();
        var response = await client.PostAsync($"/api/v1/test-sign-in-without-start?userId={id}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("Nexus.Auth", client.Cookies.Keys);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
        Assert.DoesNotContain("Nexus.Auth", client.Cookies.Keys);
    }

    [Fact]
    public async Task A_changed_security_stamp_ends_existing_sessions_once_the_stamp_is_next_checked()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();
        using var other = client.CopyCookiesTo(_factory.CreateTestClient());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/test-change-security-stamp")).StatusCode);

        // Identity checks the stamp at most every 30 minutes, so the change takes effect at the next check.
        Assert.Equal(HttpStatusCode.OK, await MeAsync(other));
        _factory.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(other));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task An_unchanged_security_stamp_keeps_the_session_after_the_check()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        _factory.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
    }

    [Fact]
    public async Task The_session_cookie_is_http_only_same_site_strict_and_secure_with_a_persistent_expiry()
    {
        using var client = _factory.CreateTestClient();

        await client.RegisterNewUserAsync();

        var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith("Nexus.Auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_antiforgery_cookie_is_http_only_same_site_strict_and_secure()
    {
        using var client = _factory.CreateTestClient();

        await client.FetchTokenAsync();

        var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith("Nexus.Antiforgery=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Testing", "https", true)]
    [InlineData("Production", "https", true)]
    [InlineData("Staging", "https", true)]
    [InlineData("Development", "http", false)]
    [InlineData("Development", "https", true)]
    public async Task Cookies_are_secure_in_every_environment_except_Development_over_plain_http(string environment, string scheme, bool secure)
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString, environment) { RegistrationEnabled = true };
        using var client = factory.CreateTestClient(scheme);

        await client.FetchTokenAsync();
        var antiforgery = Assert.Single(client.LastSetCookies, c => c.StartsWith("Nexus.Antiforgery=", StringComparison.Ordinal));
        await client.RegisterNewUserAsync();
        var auth = Assert.Single(client.LastSetCookies, c => c.StartsWith("Nexus.Auth=", StringComparison.Ordinal));

        Assert.Equal(secure, auth.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(secure, antiforgery.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("httponly", auth, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", auth, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", antiforgery, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", antiforgery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Outside_Development_a_request_that_is_not_https_fails_closed_instead_of_issuing_an_insecure_antiforgery_cookie()
    {
        // A TLS-terminating proxy must be trusted through ForwardedHeaders configuration so that the API sees https.
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString, "Production");
        using var client = factory.CreateTestClient("http");

        var response = await client.GetAsync("/api/v1/auth/antiforgery");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(client.LastSetCookies);
    }

    [Fact]
    public void The_lifetimes_are_named_constants_in_one_place()
    {
        Assert.Equal(TimeSpan.FromDays(14), Nexus.Api.Authentication.SessionLifetime.Sliding);
        Assert.Equal(TimeSpan.FromDays(30), Nexus.Api.Authentication.SessionLifetime.Absolute);
    }
}
