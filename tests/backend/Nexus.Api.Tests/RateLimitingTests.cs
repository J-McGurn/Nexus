using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Nexus.Api.RateLimiting;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>The rate limits: 10 sign-ins a minute and 5 registrations an hour per client IP address, both configurable.</summary>
public sealed class RateLimitingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NexusApiFactory Factory(int signIn, string signInWindow = "01:00:00", int registration = 1000) =>
        new(TestDatabase.ConnectionString)
        {
            RelaxRateLimits = false,
            Settings =
            {
                ["RateLimiting:SignIn:PermitLimit"] = signIn.ToString(),
                ["RateLimiting:SignIn:Window"] = signInWindow,
                ["RateLimiting:Registration:PermitLimit"] = registration.ToString(),
            },
        };

    private static Task<HttpResponseMessage> WrongSignInAsync(TestClient client, string? address = null) =>
        client.SendAsync(
            HttpMethod.Post,
            "/api/v1/auth/sign-in",
            new { email = TestClient.NewEmail(), password = TestClient.Password },
            headers: address is null ? null : new Dictionary<string, string> { [NexusApiFactory.RemoteAddressHeader] = address });

    [Fact]
    public void The_shipped_configuration_holds_the_agreed_limits()
    {
        var path = Path.Combine(RepositoryRoot(), "src", "backend", "Nexus.Api", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path).Build();
        var options = configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()!;

        Assert.Equal(10, options.SignIn.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.SignIn.Window);
        Assert.Equal(5, options.Registration.PermitLimit);
        Assert.Equal(TimeSpan.FromHours(1), options.Registration.Window);
    }

    [Fact]
    public void The_defaults_in_code_match_the_shipped_configuration()
    {
        var options = new RateLimitingOptions();

        Assert.Equal(10, options.SignIn.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.SignIn.Window);
        Assert.Equal(5, options.Registration.PermitLimit);
        Assert.Equal(TimeSpan.FromHours(1), options.Registration.Window);
    }

    [Fact]
    public async Task With_the_shipped_defaults_the_eleventh_sign_in_in_a_minute_is_limited()
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString) { RelaxRateLimits = false };
        using var client = factory.CreateTestClient();

        for (var i = 1; i <= 10; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongSignInAsync(client)).StatusCode);
    }

    [Fact]
    public async Task With_the_shipped_defaults_the_sixth_registration_in_an_hour_is_limited()
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString) { RelaxRateLimits = false };
        using var client = factory.CreateTestClient();

        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(TestClient.NewEmail())).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.RegisterAsync(TestClient.NewEmail())).StatusCode);
    }

    [Fact]
    public async Task Configuration_overrides_the_limit()
    {
        using var factory = Factory(signIn: 2);
        using var client = factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongSignInAsync(client)).StatusCode);
    }

    [Fact]
    public async Task A_limited_request_gets_429_with_Retry_After_and_a_Problem_Details_body()
    {
        using var factory = Factory(signIn: 1);
        using var client = factory.CreateTestClient();
        await WrongSignInAsync(client);

        var response = await WrongSignInAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var retryAfter = Assert.Single(response.Headers.GetValues("Retry-After"));
        Assert.InRange(int.Parse(retryAfter), 1, 3600);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal("rate_limited", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Requests_are_counted_per_client_address()
    {
        using var factory = Factory(signIn: 2);
        using var client = factory.CreateTestClient();

        await WrongSignInAsync(client, "10.0.0.1");
        await WrongSignInAsync(client, "10.0.0.1");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongSignInAsync(client, "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client, "10.0.0.2")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client, "10.0.0.2")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongSignInAsync(client, "10.0.0.2")).StatusCode);
    }

    [Fact]
    public async Task Forwarded_headers_are_not_trusted_unless_proxies_are_configured()
    {
        using var factory = Factory(signIn: 2);
        using var client = factory.CreateTestClient();

        // The same connection address, with a different X-Forwarded-For each time: still one partition.
        for (var i = 1; i <= 2; i++)
        {
            await client.SendAsync(
                HttpMethod.Post,
                "/api/v1/auth/sign-in",
                new { email = TestClient.NewEmail(), password = TestClient.Password },
                headers: new Dictionary<string, string> { ["X-Forwarded-For"] = $"203.0.113.{i}" });
        }

        var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/v1/auth/sign-in",
            new { email = TestClient.NewEmail(), password = TestClient.Password },
            headers: new Dictionary<string, string> { ["X-Forwarded-For"] = "203.0.113.99" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Forwarded_headers_are_used_from_a_configured_proxy_only()
    {
        using var trusted = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            RelaxRateLimits = false,
            Settings =
            {
                ["RateLimiting:SignIn:PermitLimit"] = "1",
                ["RateLimiting:SignIn:Window"] = "01:00:00",
                ["ForwardedHeaders:KnownProxies:0"] = "10.9.9.9",
            },
        };
        using var client = trusted.CreateTestClient();

        async Task<HttpStatusCode> SignInAsync(string proxy, string forwardedFor) =>
            (await client.SendAsync(
                HttpMethod.Post,
                "/api/v1/auth/sign-in",
                new { email = TestClient.NewEmail(), password = TestClient.Password },
                headers: new Dictionary<string, string> { [NexusApiFactory.RemoteAddressHeader] = proxy, ["X-Forwarded-For"] = forwardedFor })).StatusCode;

        // From the configured proxy, the forwarded address is the client, so two clients have two partitions.
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync("10.9.9.9", "198.51.100.1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync("10.9.9.9", "198.51.100.2"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInAsync("10.9.9.9", "198.51.100.1"));

        // From anywhere else the header is ignored, so changing it does not change the partition.
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync("10.7.7.7", "198.51.100.10"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInAsync("10.7.7.7", "198.51.100.11"));
    }

    [Fact]
    public async Task Sign_in_and_registration_have_separate_limits()
    {
        using var factory = Factory(signIn: 1000, registration: 1);
        using var client = factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(TestClient.NewEmail())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.RegisterAsync(TestClient.NewEmail())).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
    }

    [Fact]
    public async Task Other_endpoints_are_not_limited()
    {
        using var factory = Factory(signIn: 1, registration: 1);
        using var client = factory.CreateTestClient();

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/antiforgery")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        }
    }

    [Fact]
    public async Task Requests_are_allowed_again_after_the_window()
    {
        using var factory = Factory(signIn: 1, signInWindow: "00:00:01");
        using var client = factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await WrongSignInAsync(client)).StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await WrongSignInAsync(client)).StatusCode);
    }

    [Fact]
    public async Task A_request_counts_whether_or_not_it_succeeds()
    {
        using var factory = Factory(signIn: 2);
        using var registering = factory.CreateTestClient();
        var (_, email) = await registering.RegisterNewUserAsync();
        using var client = factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SignInAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SignInAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SignInAsync(email)).StatusCode);
    }

    [Theory]
    [InlineData("RateLimiting:SignIn:PermitLimit", "0")]
    [InlineData("RateLimiting:Registration:Window", "00:00:00")]
    public void An_invalid_limit_stops_the_application_from_starting(string key, string value)
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString) { Settings = { [key] = value } };

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }
}
