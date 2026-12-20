using Microsoft.Extensions.Configuration;
using Npgsql;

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

    public static string ConnectionString { get; } = Resolve();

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
