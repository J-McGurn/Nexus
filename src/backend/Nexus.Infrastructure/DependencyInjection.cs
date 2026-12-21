using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Nexus";
    public const string DatabaseHealthCheckName = "database";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"The database connection string 'ConnectionStrings:{ConnectionStringName}' is not configured. " +
                "Set it with 'dotnet user-secrets' or the 'ConnectionStrings__Nexus' environment variable. " +
                "See docs/operations/backend-development.md.");
        }

        services.AddDbContext<NexusDbContext>(options => options.UseNpgsql(connectionString));

        services.AddHealthChecks()
            .AddDbContextCheck<NexusDbContext>(DatabaseHealthCheckName, customTestQuery: CheckDatabaseAsync);

        return services;
    }

    // The default check only reports whether a connection could be made, and discards the reason when it could not.
    // Running a query lets the failure surface as an exception, which the health check records so that it can be logged.
    private static async Task<bool> CheckDatabaseAsync(NexusDbContext context, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
        return true;
    }
}
