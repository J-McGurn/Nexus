using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexus.Api.Tests.Support;
using Nexus.Infrastructure;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>
/// Hosts the API in memory against the test database only.
/// <para>
/// The application's own <see cref="NexusDbContext"/> registration is removed and replaced, so no configuration
/// source (including an inherited <c>ConnectionStrings__Nexus</c> environment variable or the API's user secrets)
/// can decide which database the tests use. The connection string is also checked to name <c>nexus_test</c>.
/// </para>
/// <para>
/// The host also gets a clock that tests can move, the test-only owned entity and its endpoints, and a way to
/// choose the client IP address, which the in-memory server does not provide. Rate limits are raised unless a test
/// sets them, so that tests that are not about rate limiting never trip them.
/// </para>
/// </summary>
internal sealed class NexusApiFactory : WebApplicationFactory<Program>
{
    /// <summary>A request header that sets the client IP address in the test host.</summary>
    public const string RemoteAddressHeader = "X-Test-Remote-Address";

    private readonly string _connectionString;
    private readonly string _environment;

    public NexusApiFactory(string connectionString, string environment = "Testing")
    {
        _connectionString = TestDatabase.EnsureIsTestDatabase(connectionString);
        _environment = environment;
    }

    /// <summary>The clock that the cookie handler, Identity and the application use.</summary>
    public MutableTimeProvider Clock { get; } = new();

    /// <summary>Overrides <c>Registration:Enabled</c>. Null leaves the configuration of the environment alone.</summary>
    public bool? RegistrationEnabled { get; init; } = true;

    /// <summary>Raises the sign-in and registration limits so that they do not interfere with a test.</summary>
    public bool RelaxRateLimits { get; init; } = true;

    /// <summary>Further configuration values.</summary>
    public Dictionary<string, string?> Settings { get; } = [];

    /// <summary>Runs against the services after the defaults, for tests that replace a service.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        // The API fails fast without a connection string, so one must exist at startup. It is the test
        // connection string, but it is not relied on: the DbContext registration is replaced below.
        builder.UseSetting("ConnectionStrings:Nexus", _connectionString);

        if (RegistrationEnabled is { } enabled)
        {
            builder.UseSetting("Registration:Enabled", enabled ? "true" : "false");
        }

        if (RelaxRateLimits)
        {
            builder.UseSetting("RateLimiting:SignIn:PermitLimit", "100000");
            builder.UseSetting("RateLimiting:Registration:PermitLimit", "100000");
            builder.UseSetting("RateLimiting:Upload:PermitLimit", "100000");
        }

        // Background sync reads the shared test database, so only a test that asks for it has a worker.
        builder.UseSetting("Calendar:Sync:Enabled", "false");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<NexusDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<NexusDbContext>>();
            services.AddNexusDbContext(_connectionString, TestDatabase.ConfigureModel);

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.AddAuthorizationBuilder()
                .AddPolicy(TestEndpointsStartupFilter.NeverPolicy, policy => policy.RequireClaim("never-granted"));

            services.AddSingleton<TestEndpointRegistry>();
            services.AddSingleton<IStartupFilter, TestEndpointsStartupFilter>();
            services.AddSingleton<IStartupFilter, RemoteAddressStartupFilter>();

            ConfigureServices?.Invoke(services);
        });
    }

    /// <summary>A client that keeps its own cookies, so that tests can read, replay and alter them.</summary>
    public TestClient CreateTestClient(string scheme = "https")
    {
        var http = CreateDefaultClient(new Uri($"{scheme}://localhost"));
        return new TestClient(http);
    }

    private sealed class RemoteAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteAddressHeader, out var value) && IPAddress.TryParse(value, out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await continuation();
            });
            next(app);
        };
    }
}
