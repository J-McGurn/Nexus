using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Application.Calendars;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Identity;
using Nexus.Application.Notes;
using Nexus.Application.Preferences;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Infrastructure.Calendars;
using Nexus.Infrastructure.Calendars.Google;
using Nexus.Infrastructure.Identity;
using Nexus.Infrastructure.Notes;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Preferences;
using Nexus.Infrastructure.Projects;
using Nexus.Infrastructure.Tasks;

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

        services.AddNexusDbContext(connectionString);
        services.AddNexusIdentity();

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IAccountRegistrar, AccountRegistrar>();
        services.AddScoped<IUserPreferencesService, UserPreferencesService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<ITaskService, TaskService>();
        services.AddScoped<ITaskKeys, TaskKeys>();
        services.AddScoped<ITaskActivityService, TaskActivityService>();
        services.AddOptions<NoteAttachmentOptions>();
        services.AddScoped<INoteFolderService, NoteFolderService>();
        services.AddScoped<INoteService, NoteService>();
        services.AddScoped<INoteAttachmentService, NoteAttachmentService>();
        services.AddSingleton<IRecurrenceExpander, IcalRecurrenceExpander>();
        services.AddScoped<ICalendarService, CalendarService>();
        services.AddSingleton<ITokenProtector, AesGcmTokenProtector>();
        services.AddScoped<IGoogleConnectionService, GoogleConnectionService>();
        services.AddScoped<IGoogleCalendarSelection, GoogleCalendarSelection>();
        services.AddScoped<ICalendarSyncEngine, GoogleSyncEngine>();
        services.AddScoped<IDueCalendarAccounts, DueCalendarAccounts>();
        services.AddScoped<ICalendarOutbox, CalendarOutbox>();
        services.AddScoped<ICalendarChannelLookup, CalendarChannelLookup>();

        services.AddHealthChecks()
            .AddDbContextCheck<NexusDbContext>(DatabaseHealthCheckName, customTestQuery: CheckDatabaseAsync);

        return services;
    }

    /// <summary>
    /// Registers the database context. It is public so that the tests, which must be bound to the test database
    /// whatever the configuration contains, register the same context with their own connection string.
    /// Migrations are applied by the operator (<c>dotnet ef database update</c>), never at startup.
    /// </summary>
    public static IServiceCollection AddNexusDbContext(
        this IServiceCollection services, string connectionString, Action<DbContextOptionsBuilder>? configure = null)
    {
        services.AddDbContext<NexusDbContext>(options =>
        {
            options.UseNpgsql(connectionString);
            configure?.Invoke(options);
        });
        return services;
    }

    /// <summary>
    /// Registers Identity's user manager and EF Core stores with the agreed password policy. The API adds the
    /// sign-in manager and the cookie, because they depend on the web framework.
    /// </summary>
    public static IServiceCollection AddNexusIdentity(this IServiceCollection services)
    {
        services
            .AddIdentityCore<NexusUser>(options =>
            {
                options.User.RequireUniqueEmail = true;

                // Length only. No composition rules. The maximum is added by MaximumLengthPasswordValidator.
                options.Password.RequiredLength = PasswordPolicy.MinimumLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;

                // Identity's other defaults are kept, including lockout after repeated failed sign-ins.
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddEntityFrameworkStores<NexusDbContext>();

        services.AddScoped<IPasswordValidator<NexusUser>, MaximumLengthPasswordValidator>();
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
