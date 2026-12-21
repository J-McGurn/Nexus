using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>
/// Antiforgery synchroniser tokens: cookie and header must both be valid, match, and match the identity they were
/// issued for.
/// </summary>
public sealed class AntiforgeryTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string UnsafeAnonymous = "/api/v1/test-unsafe-anonymous";

    private static async Task AssertRejectedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonElementAsync();
        Assert.Equal("antiforgery_token_invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_token_endpoint_is_anonymous_not_cached_and_sets_the_antiforgery_cookie()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.GetAsync("/api/v1/auth/antiforgery");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("Nexus.Antiforgery", client.Cookies.Keys);
        var token = (await response.Content.ReadFromJsonElementAsync()).GetProperty("token").GetString();
        Assert.False(string.IsNullOrEmpty(token));
    }

    [Fact]
    public async Task No_cookie_and_no_header_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        await AssertRejectedAsync(await client.PostAsync(UnsafeAnonymous, token: TokenMode.None));
        await AssertRejectedAsync(await client.PostAsync("/api/v1/auth/sign-in", new { email = TestClient.NewEmail(), password = TestClient.Password }, TokenMode.None));
    }

    [Fact]
    public async Task A_cookie_without_a_header_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        await client.FetchTokenAsync();

        await AssertRejectedAsync(await client.PostAsync(UnsafeAnonymous, token: TokenMode.None));
    }

    [Fact]
    public async Task A_header_without_a_cookie_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        var token = await client.FetchTokenAsync();
        client.RemoveCookie("Nexus.Antiforgery");

        await AssertRejectedAsync(await client.PostAsync(UnsafeAnonymous, token: TokenMode.Value(token)));
    }

    [Fact]
    public async Task A_cookie_with_a_garbage_header_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        await client.FetchTokenAsync();

        await AssertRejectedAsync(await client.PostAsync(UnsafeAnonymous, token: TokenMode.Value("garbage")));
    }

    [Fact]
    public async Task A_cookie_from_one_session_and_a_header_from_another_is_rejected()
    {
        using var first = _factory.CreateTestClient();
        using var second = _factory.CreateTestClient();
        await first.FetchTokenAsync();
        var otherToken = await second.FetchTokenAsync();

        await AssertRejectedAsync(await first.PostAsync(UnsafeAnonymous, token: TokenMode.Value(otherToken)));
    }

    [Fact]
    public async Task A_matching_cookie_and_header_is_accepted_for_an_anonymous_request()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.PostAsync(UnsafeAnonymous);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Registration_sign_in_and_sign_out_are_protected_like_every_other_unsafe_request()
    {
        using var client = _factory.CreateTestClient();

        await AssertRejectedAsync(await client.PostAsync("/api/v1/auth/register", new { email = TestClient.NewEmail(), password = TestClient.Password }, TokenMode.None));
        await AssertRejectedAsync(await client.PostAsync("/api/v1/auth/sign-in", new { email = TestClient.NewEmail(), password = TestClient.Password }, TokenMode.None));
        await AssertRejectedAsync(await client.PostAsync("/api/v1/auth/sign-out", token: TokenMode.None));
    }

    [Fact]
    public async Task A_token_fetched_before_sign_in_is_rejected_after_it_and_one_fetched_while_signed_in_is_accepted()
    {
        using var registering = _factory.CreateTestClient();
        var (_, email) = await registering.RegisterNewUserAsync();
        using var client = _factory.CreateTestClient();
        var anonymousToken = await client.FetchTokenAsync();
        var signIn = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestClient.Password }, TokenMode.Value(anonymousToken));
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);

        await AssertRejectedAsync(await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "teal" }, TokenMode.Value(anonymousToken)));

        client.ForgetToken();
        var response = await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "teal" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_request_without_the_header_is_rejected()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();
        await client.FetchTokenAsync();

        await AssertRejectedAsync(await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "teal" }, TokenMode.None));
    }

    [Fact]
    public async Task A_token_fetched_while_signed_in_is_rejected_after_signing_out()
    {
        using var client = _factory.CreateTestClient();
        var (_, email) = await client.RegisterNewUserAsync();
        var signedInToken = await client.FetchTokenAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/sign-out", token: TokenMode.Value(signedInToken))).StatusCode);

        await AssertRejectedAsync(await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestClient.Password }, TokenMode.Value(signedInToken)));

        // A fresh token for the anonymous identity works again.
        client.ForgetToken();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestClient.Password })).StatusCode);
    }

    [Fact]
    public async Task Safe_methods_need_no_token()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        var response = await client.SendAsync(HttpMethod.Get, "/api/v1/me", token: TokenMode.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task An_unauthenticated_unsafe_request_to_a_protected_endpoint_is_answered_401_before_the_token_is_checked()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.PutAsync("/api/v1/me/preferences", new { theme = "dark", accent = "teal" }, TokenMode.None);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// The coverage test: every endpoint under /api/v1 with a method that is not safe rejects a request
    /// that has no token. The endpoint list is read from the application, so a new endpoint is covered at once.
    /// </summary>
    [Fact]
    public async Task Every_unsafe_endpoint_rejects_a_request_without_a_token()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();
        await client.FetchTokenAsync();

        _ = await client.GetAsync("/api/v1/me"); // The host is started, so that every endpoint exists.
        var unsafeEndpoints = TestEndpointRegistry.AllEndpoints(_factory.Services)
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal))
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Where(m => !HttpMethods.IsGet(m) && !HttpMethods.IsHead(m) && !HttpMethods.IsOptions(m) && !HttpMethods.IsTrace(m))
                .Select(m => (Method: m, Pattern: e.RoutePattern.RawText!.TrimEnd('/'))))
            .Distinct()
            .ToList();

        // Guards the guard: the list must contain the endpoints that matter, or the test proves nothing.
        Assert.Contains(unsafeEndpoints, e => e.Pattern.EndsWith("/auth/sign-in", StringComparison.Ordinal));
        Assert.Contains(unsafeEndpoints, e => e.Pattern.EndsWith("/auth/sign-out", StringComparison.Ordinal));
        Assert.Contains(unsafeEndpoints, e => e.Pattern.EndsWith("/auth/register", StringComparison.Ordinal));
        Assert.Contains(unsafeEndpoints, e => e.Method == "PUT" && e.Pattern.EndsWith("/me/preferences", StringComparison.Ordinal));
        Assert.Contains(unsafeEndpoints, e => e.Method == "DELETE" && e.Pattern.Contains("/test-notes/", StringComparison.Ordinal));

        foreach (var (method, pattern) in unsafeEndpoints)
        {
            var path = System.Text.RegularExpressions.Regex.Replace(pattern, @"\{[^}]+\}", Guid.NewGuid().ToString());
            // Signed in, so that authorization passes and the antiforgery check is what decides.
            var response = await client.SendAsync(new HttpMethod(method), path, new { }, TokenMode.None);

            Assert.True(
                response.StatusCode == HttpStatusCode.BadRequest
                    && (await response.Content.ReadFromJsonElementAsync()).TryGetProperty("code", out var code)
                    && code.GetString() == "antiforgery_token_invalid",
                $"{method} {pattern} accepted a request without an antiforgery token (status {(int)response.StatusCode}).");
        }
    }
}

internal static class HttpContentJsonExtensions
{
    public static async Task<JsonElement> ReadFromJsonElementAsync(this HttpContent content) =>
        await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<JsonElement>(content, TestContext.Current.CancellationToken);
}
