using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Nexus.Api.Health;

namespace Nexus.Api.Tests;

public class HealthEndpointTests
{
    [Fact]
    public async Task Health_reports_healthy_when_the_database_is_reachable()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal("Healthy", body.Status);
        Assert.Equal("Healthy", body.Checks["database"]);
    }

    [Fact]
    public async Task Health_reports_service_unavailable_when_the_database_is_unreachable()
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("127.0.0.1", body);
        Assert.DoesNotContain("nexus_unreachable", body);
    }
}
