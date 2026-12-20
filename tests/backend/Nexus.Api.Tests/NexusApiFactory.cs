using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>
/// Hosts the API in memory against the test database only.
/// <para>
/// The application's own <see cref="NexusDbContext"/> registration is removed and replaced, so no configuration
/// source (including an inherited <c>ConnectionStrings__Nexus</c> environment variable or the API's user secrets)
/// can decide which database the tests use. The connection string is also checked to name <c>nexus_test</c>.
/// </para>
/// </summary>
internal sealed class NexusApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly string _environment;

    public NexusApiFactory(string connectionString, string environment = "Testing")
    {
        _connectionString = TestDatabase.EnsureIsTestDatabase(connectionString);
        _environment = environment;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        // The API fails fast without a connection string, so one must exist at startup. It is the test
        // connection string, but it is not relied on: the DbContext registration is replaced below.
        builder.UseSetting("ConnectionStrings:Nexus", _connectionString);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<NexusDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<NexusDbContext>>();
            services.AddDbContext<NexusDbContext>(options => options.UseNpgsql(_connectionString));
        });
    }
}
