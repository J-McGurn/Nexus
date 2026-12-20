using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Nexus.Api.Tests;

/// <summary>These tests never open a database connection, so the connection string is a placeholder.</summary>
public class ApiConventionTests
{
    private const string SecretMarker = "Password=very-secret-marker";

    [Fact]
    public async Task Unknown_routes_return_Problem_Details()
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/does-not-exist", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Unhandled_exceptions_return_a_generic_500_Problem_Details_response(string environment)
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, environment)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<HealthCheckService>();
                services.AddSingleton<HealthCheckService, ThrowingHealthCheckService>();
            }));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(500, document.RootElement.GetProperty("status").GetInt32());

        // Nothing about the exception may reach the client.
        Assert.DoesNotContain(SecretMarker, body);
        Assert.DoesNotContain(nameof(ThrowingHealthCheckService), body);
        Assert.DoesNotContain(nameof(InvalidOperationException), body);
        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at Nexus.", body);
    }

    [Fact]
    public async Task OpenApi_document_describes_the_versioned_health_route()
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, "Development");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/health", out _));
    }

    private sealed class ThrowingHealthCheckService : HealthCheckService
    {
        public override Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException($"Simulated failure. {SecretMarker}");
    }
}
