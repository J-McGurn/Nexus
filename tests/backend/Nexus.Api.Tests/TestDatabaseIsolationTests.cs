using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>Proves that tests cannot reach the development database, whatever the environment contains.</summary>
public class TestDatabaseIsolationTests
{
    [Theory]
    [InlineData("Host=localhost;Port=5433;Database=nexus_dev;Username=u")]
    [InlineData("Host=localhost;Port=5433;Database=postgres;Username=u")]
    [InlineData("Host=localhost;Port=5433;Database=NEXUS_TEST;Username=u")]
    [InlineData("Host=localhost;Port=5433;Database=nexus_test2;Username=u")]
    [InlineData("Host=localhost;Port=5433;Username=u")]
    [InlineData("this is not a connection string")]
    public void Connection_strings_that_do_not_name_the_test_database_are_refused(string connectionString)
    {
        Assert.Throws<InvalidOperationException>(() => TestDatabase.EnsureIsTestDatabase(connectionString));
        Assert.Throws<InvalidOperationException>(() => new NexusApiFactory(connectionString));
    }

    [Fact]
    public void The_test_database_connection_string_is_accepted()
    {
        Assert.Equal(TestDatabase.Unreachable, TestDatabase.EnsureIsTestDatabase(TestDatabase.Unreachable));
    }

    [Fact]
    public void The_refusal_message_does_not_echo_the_connection_string()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDatabase.EnsureIsTestDatabase("Host=localhost;Database=nexus_dev;Username=u;Password=do-not-print"));

        Assert.DoesNotContain("do-not-print", exception.Message);
    }
}

/// <summary>Changes a process-wide environment variable, so it must not run alongside other tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentVariableCollection
{
    public const string Name = "Environment variables";
}

[Collection(EnvironmentVariableCollection.Name)]
public class InheritedEnvironmentTests
{
    private const string Variable = "ConnectionStrings__Nexus";

    /// <summary>Points at a closed port, so even a failure of the isolation could not reach real data.</summary>
    private const string DevelopmentLikeValue = "Host=127.0.0.1;Port=1;Database=nexus_dev;Username=nexus_unreachable;Timeout=2";

    [Fact]
    public async Task An_inherited_development_connection_string_does_not_change_the_database_used()
    {
        var original = Environment.GetEnvironmentVariable(Variable);
        Environment.SetEnvironmentVariable(Variable, DevelopmentLikeValue);
        try
        {
            await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
            using var client = factory.CreateClient();

            // The database context is bound to the test database whatever the inherited environment contains.
            using var scope = factory.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<NexusDbContext>().Database;
            Assert.Equal(TestDatabase.Name, database.GetDbConnection().Database);

            var response = await client.GetAsync("/api/v1/health", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, original);
        }
    }
}
