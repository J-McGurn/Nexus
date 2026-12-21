using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Nexus.Api.Tests.Support;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>
/// Supplies the connection string for the separate local test database.
/// It comes from user secrets or the <c>ConnectionStrings__NexusTest</c> environment variable,
/// never from a committed file. A distinct key keeps tests away from the development database, and
/// <see cref="EnsureIsTestDatabase"/> refuses any connection string that does not name <see cref="Name"/>.
/// </summary>
internal static class TestDatabase
{
    public const string Name = "nexus_test";
    public const string ConfigurationKey = "ConnectionStrings:NexusTest";

    /// <summary>A connection string that cannot connect: nothing listens on port 1.</summary>
    public const string Unreachable = $"Host=127.0.0.1;Port=1;Database={Name};Username=nexus_unreachable;Timeout=2";

    private static readonly Lazy<string> Prepared = new(() => PrepareDatabase(Resolve()));

    /// <summary>The test connection string, after the database has been migrated. Tests that never use it never need a database.</summary>
    public static string ConnectionString => Prepared.Value;

    /// <summary>
    /// Adds the test-only entity to the model. The test database is built from the real migrations, then the test
    /// entity's table is added by hand, so the model here has one more entity than the migrations know about.
    /// </summary>
    public static void ConfigureModel(DbContextOptionsBuilder options) =>
        options
#pragma warning disable EF1001 // Replacing IModelCustomizer is the supported way to extend the model per host.
            .ReplaceService<IModelCustomizer, TestModelCustomizer>()
#pragma warning restore EF1001
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));

    /// <summary>
    /// Applies the application's migrations to the test database (never <c>EnsureCreated</c>), then creates the table
    /// of the test-only entity. Runs once per test run, before any test connects.
    /// </summary>
    private static string PrepareDatabase(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(connectionString);
        ConfigureModel(options);
        using var context = new NexusDbContext(options.Options, new FixedCurrentUser(null));
        context.Database.Migrate();
        context.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "TestNotes" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OwnerId" uuid NOT NULL REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                "Text" character varying(200) NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_TestNotes_OwnerId" ON "TestNotes" ("OwnerId");
            """);
        return connectionString;
    }

    /// <summary>Throws unless the connection string targets exactly the test database.</summary>
    public static string EnsureIsTestDatabase(string connectionString)
    {
        string? database;
        try
        {
            database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("The test connection string could not be parsed, so it cannot be verified as the test database.");
        }

        if (!string.Equals(database, Name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing to run: the test connection string must target the '{Name}' database, but it targets '{database}'.");
        }

        return connectionString;
    }

    private static string Resolve()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(TestDatabase).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"The test database connection string '{ConfigurationKey}' is not configured. " +
                "Start the local database, then set it with 'dotnet user-secrets' for the test project " +
                "or the 'ConnectionStrings__NexusTest' environment variable. " +
                "See docs/operations/backend-development.md.");
        }

        return EnsureIsTestDatabase(connectionString);
    }
}
