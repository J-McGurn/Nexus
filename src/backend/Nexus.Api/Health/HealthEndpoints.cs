using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Nexus.Api.Health;

public static class HealthEndpoints
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    public static RouteGroupBuilder MapHealthEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/health", GetHealthAsync)
            .WithName("GetHealth")
            .WithSummary("Reports API health, including a live database connectivity check.")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return group;
    }

    private static async Task<IResult> GetHealthAsync(
        HealthCheckService healthChecks,
        ILoggerFactory loggerFactory,
        CancellationToken requestAborted)
    {
        var logger = loggerFactory.CreateLogger(typeof(HealthEndpoints).FullName!);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        timeout.CancelAfter(CheckTimeout);

        HealthReport report;
        try
        {
            report = await healthChecks.CheckHealthAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested)
        {
            logger.LogWarning("Health check did not complete within {Timeout}.", CheckTimeout);
            return Unavailable();
        }

        if (report.Status != HealthStatus.Healthy)
        {
            foreach (var (name, entry) in report.Entries.Where(e => e.Value.Status != HealthStatus.Healthy))
            {
                logger.LogWarning(entry.Exception, "Health check {Check} reported {Status}.", name, entry.Status);
            }

            return Unavailable();
        }

        var checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString());
        return Results.Ok(new HealthResponse(report.Status.ToString(), checks));
    }

    private static IResult Unavailable() =>
        Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service unavailable",
            detail: "A required dependency, such as the database, is not reachable.");
}
