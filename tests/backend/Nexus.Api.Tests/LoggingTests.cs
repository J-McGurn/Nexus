using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>
/// These tests host the API with its real <c>appsettings.json</c>, so they exercise the production logging
/// configuration: the same formatter options, scopes and level filters.
/// </summary>
public class LoggingTests
{
    private const string HealthEndpointCategory = "Nexus.Api.Health.HealthEndpoints";
    private const string HealthCheckServiceCategory = "Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService";
    private const string SqlCommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Console_logging_is_structured_json_with_scopes_and_utc_timestamps(string environment)
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, environment);
        using var client = factory.CreateClient();

        var console = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;
        var json = factory.Services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue;

        Assert.Equal(ConsoleFormatterNames.Json, console.FormatterName);
        Assert.True(json.IncludeScopes);
        Assert.True(json.UseUtcTimestamp);
        Assert.False(string.IsNullOrWhiteSpace(json.TimestampFormat));
    }

    [Fact]
    public async Task Successful_health_checks_do_not_log_SQL_commands()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(logs.Entries, entry => entry.Category.StartsWith(SqlCommandCategory, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task A_failed_SQL_command_is_still_logged_as_an_error_despite_the_SQL_command_filter()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<NexusDbContext>();

        await Assert.ThrowsAnyAsync<Exception>(() => context.Database.ExecuteSqlRawAsync(
            "SELECT * FROM table_that_does_not_exist",
            TestContext.Current.CancellationToken));

        Assert.Contains(
            logs.Entries,
            entry => entry.Category == SqlCommandCategory && entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task A_failing_database_check_logs_its_exception_once_and_not_to_the_client()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        // The health check service owns this log. If it stopped recording the exception, or another component
        // logged the same exception again, this would no longer find exactly one entry.
        var failure = Assert.Single(logs.Entries, entry => entry.Exception is not null);
        Assert.Equal(HealthCheckServiceCategory, failure.Category);
        Assert.Equal(LogLevel.Error, failure.Level);
        Assert.False(string.IsNullOrWhiteSpace(failure.Exception!.Message));
        Assert.Equal("database", failure.ScopeValue("HealthCheckName"));
        Assert.DoesNotContain(failure.Exception.Message, body);
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task A_service_unavailable_response_can_be_matched_to_its_log_entries_by_trace_id(string environment)
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, environment)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problems = logs.Entries.Where(entry => entry.Level >= LogLevel.Warning).ToList();
        Assert.Contains(problems, entry => entry.Category == HealthCheckServiceCategory);
        Assert.All(problems, entry => Assert.Equal(TraceIdOf(body), entry.ScopeValue("TraceId")));
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task An_unhandled_exception_is_logged_as_an_error_that_matches_the_response_trace_id(string environment)
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, environment)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<HealthCheckService>();
                    services.AddSingleton<HealthCheckService, ThrowingHealthCheckService>();
                });
            });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = Assert.Single(
            logs.Entries,
            entry => entry.Level == LogLevel.Error && entry.Exception is InvalidOperationException);
        Assert.Equal(TraceIdOf(body), error.ScopeValue("TraceId"));
        Assert.Equal("/api/v1/health", error.ScopeValue("RequestPath"));
    }

    [Fact]
    public async Task A_trace_id_sent_by_the_client_is_used_in_the_response_and_the_logs()
    {
        const string clientTraceId = "0af7651916cd43dd8448eb211c80319c";
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/health");
        request.Headers.Add("traceparent", $"00-{clientTraceId}-b7ad6b7169203331-01");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(clientTraceId, TraceIdOf(body));
        var failure = Assert.Single(logs.Entries, entry => entry.Exception is not null);
        Assert.Equal(clientTraceId, failure.ScopeValue("TraceId"));
    }

    [Fact]
    public async Task A_health_check_that_exceeds_the_endpoint_timeout_is_logged_as_a_warning_with_the_trace_id()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<HealthCheckService>();
                    services.AddSingleton<HealthCheckService, NeverCompletingHealthCheckService>();
                });
            });
        using var client = factory.CreateClient();

        // The endpoint gives a health check five seconds, so this test takes that long.
        var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var warning = Assert.Single(logs.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(HealthEndpointCategory, warning.Category);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("did not complete", warning.Message);
        Assert.Equal(TraceIdOf(body), warning.ScopeValue("TraceId"));
    }

    /// <summary>
    /// The <c>traceId</c> of a Problem Details response is a W3C trace context value, <c>00-{trace id}-{span id}-{flags}</c>.
    /// The log scopes carry the trace id on its own, so the two are matched on that part.
    /// </summary>
    private static string TraceIdOf(string problemDetailsBody)
    {
        using var document = JsonDocument.Parse(problemDetailsBody);
        var traceparent = document.RootElement.GetProperty("traceId").GetString();
        Assert.NotNull(traceparent);
        var parts = traceparent.Split('-');
        Assert.Equal(4, parts.Length);
        return parts[1];
    }

    private sealed class ThrowingHealthCheckService : HealthCheckService
    {
        public override Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated failure.");
    }

    private sealed class NeverCompletingHealthCheckService : HealthCheckService
    {
        public override async Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable: the delay only ends by cancellation.");
        }
    }
}
