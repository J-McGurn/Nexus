using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>
/// 401 and 403 are answered as such and never as redirects, with Problem Details bodies,
/// and an anonymous or other user's request can read nothing that is protected.
/// </summary>
public sealed class ApiProtectionTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/me/preferences")]
    [InlineData("/api/v1/test-notes")]
    public async Task An_anonymous_request_to_a_protected_endpoint_is_answered_401_with_Problem_Details(string path)
    {
        using var client = _factory.CreateTestClient();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.False((int)response.StatusCode is >= 300 and < 400);
    }

    [Fact]
    public async Task An_endpoint_that_returns_Results_Ok_inside_the_group_answers_401_and_not_a_redirect()
    {
        // The framework's automatic detection misses this shape. The group's DisableCookieRedirect() covers it.
        using var client = _factory.CreateTestClient();

        var response = await client.GetAsync("/api/v1/test-results-ok");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((int)response.StatusCode is >= 300 and < 400);
    }

    [Fact]
    public async Task A_signed_in_user_who_fails_a_policy_gets_403_and_not_a_redirect()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        var response = await client.GetAsync("/api/v1/test-forbidden");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False((int)response.StatusCode is >= 300 and < 400);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Every_endpoint_that_requires_authorization_under_the_api_group_has_redirects_disabled()
    {
        using var client = _factory.CreateTestClient();
        _ = await client.GetAsync("/api/v1/me"); // The host is started, so that every endpoint exists.
        var protectedEndpoints = TestEndpointRegistry.AllEndpoints(_factory.Services)
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal))
            .Where(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any())
            .ToList();

        Assert.Contains(protectedEndpoints, e => e.RoutePattern.RawText!.TrimEnd('/').EndsWith("/me/preferences", StringComparison.Ordinal));
        Assert.Contains(protectedEndpoints, e => e.RoutePattern.RawText!.EndsWith("/test-results-ok", StringComparison.Ordinal));
        foreach (var endpoint in protectedEndpoints)
        {
            Assert.True(
                endpoint.Metadata.Any(m => m.GetType().GetInterfaces().Any(i => i.Name == "IDisableCookieRedirectMetadata")),
                $"{endpoint.RoutePattern.RawText} requires authorization but does not disable cookie redirects.");
        }
    }

    [Fact]
    public async Task No_anonymous_request_to_any_get_endpoint_under_the_api_group_is_ever_redirected()
    {
        using var client = _factory.CreateTestClient();
        _ = await client.GetAsync("/api/v1/me"); // The host is started, so that every endpoint exists.
        var paths = TestEndpointRegistry.AllEndpoints(_factory.Services)
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal))
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(e => System.Text.RegularExpressions.Regex.Replace(e.RoutePattern.RawText!, @"\{[^}]+\}", Guid.NewGuid().ToString()))
            .Where(p => !p.Contains("/health", StringComparison.Ordinal))
            // Where Google sends the browser back. Its redirect, to a fixed page of the application, is its purpose:
            // see GoogleConnectionTests.
            .Where(p => p != "/api/v1/calendar/google/callback")
            .Distinct()
            .ToList();

        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            var response = await client.GetAsync(path);
            Assert.False((int)response.StatusCode is >= 300 and < 400, $"GET {path} answered {(int)response.StatusCode}.");
        }
    }

    [Fact]
    public async Task Unknown_routes_under_the_api_are_404_Problem_Details_and_not_redirects()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.GetAsync("/api/v1/nothing-here");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Responses_about_the_user_are_not_cached()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();

        foreach (var path in new[] { "/api/v1/me", "/api/v1/me/preferences" })
        {
            var response = await client.GetAsync(path);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
    }

    [Fact]
    public async Task The_in_memory_API_has_no_cors_policy()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.SendAsync(HttpMethod.Get, "/api/v1/auth/antiforgery", headers: new Dictionary<string, string> { ["Origin"] = "https://evil.example" });

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
