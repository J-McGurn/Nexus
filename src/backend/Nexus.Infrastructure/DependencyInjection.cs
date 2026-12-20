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
            .AddDbContextCheck<NexusDbContext>(DatabaseHealthCheckName);

        return services;
    }
}
