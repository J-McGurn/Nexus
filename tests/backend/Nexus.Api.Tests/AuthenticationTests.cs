using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Tests.Support;
using Nexus.Infrastructure.Identity;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>Registration, sign-in, sign-out and the current user, against the real stores and migrations.</summary>
public sealed class AuthenticationTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registering_creates_an_account_signs_in_and_returns_the_current_user()
    {
        using var client = _factory.CreateTestClient();
        var email = TestClient.NewEmail();

        var response = await client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(email, created.GetProperty("email").GetString());
        Assert.NotEqual(Guid.Empty, created.GetProperty("id").GetGuid());

        var me = await client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(created.GetProperty("id").GetGuid(), body.GetProperty("id").GetGuid());
        Assert.Equal(email, body.GetProperty("email").GetString());
    }

    [Fact]
    public async Task A_registered_address_is_stored_as_the_user_name_and_is_unverified()
    {
        using var client = _factory.CreateTestClient();
        var (id, email) = await client.RegisterNewUserAsync();

        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<NexusUser>>().FindByIdAsync(id.ToString());

        Assert.NotNull(user);
        Assert.Equal(email, user.UserName);
        Assert.Equal(email, user.Email);
        Assert.False(user.EmailConfirmed);
        Assert.Equal(email.ToUpperInvariant(), user.NormalizedUserName);
    }

    [Fact]
    public async Task Surrounding_spaces_are_removed_and_case_is_kept_but_ignored_for_uniqueness()
    {
        using var client = _factory.CreateTestClient();
        var local = $"Mixed.Case-{Guid.NewGuid():N}";

        var first = await client.RegisterAsync($"  {local}@Example.Test  ");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal($"{local}@Example.Test", body.GetProperty("email").GetString());

        using var other = _factory.CreateTestClient();
        var second = await other.RegisterAsync($"{local.ToUpperInvariant()}@EXAMPLE.TEST");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("email_already_registered", problem.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("two@@example.test")]
    [InlineData("a@b")]
    [InlineData("white space@example.test")]
    [InlineData("@example.test")]
    [InlineData("user@")]
    public async Task An_address_that_is_not_valid_is_rejected_as_a_validation_problem(string email)
    {
        using var client = _factory.CreateTestClient();

        var response = await client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty("email", out _));
    }

    [Fact]
    public async Task The_database_refuses_a_second_account_with_the_same_normalised_address_even_if_the_application_check_is_bypassed()
    {
        var email = TestClient.NewEmail();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NexusDbContext>();
        db.Users.Add(NewUser(email));
        await db.SaveChangesAsync(Ct);

        using var second = _factory.Services.CreateScope();
        var other = second.ServiceProvider.GetRequiredService<NexusDbContext>();
        other.Users.Add(NewUser(email));

        await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync(Ct));

        static NexusUser NewUser(string address) => new()
        {
            Id = Guid.CreateVersion7(),
            UserName = address,
            Email = address,
            NormalizedUserName = address.ToUpperInvariant(),
            NormalizedEmail = address.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        };
    }

    [Fact]
    public async Task Concurrent_registrations_of_one_address_create_one_account_and_the_rest_are_conflicts()
    {
        var email = TestClient.NewEmail();
        var clients = Enumerable.Range(0, 8).Select(_ => _factory.CreateTestClient()).ToList();
        try
        {
            // Each client fetches its token first, so that the registrations themselves are what race.
            await Task.WhenAll(clients.Select(c => c.FetchTokenAsync()));

            var responses = await Task.WhenAll(clients.Select(c => c.PostAsync("/api/v1/auth/register", new { email, password = TestClient.Password })));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"Unexpected {(int)r.StatusCode}."));
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public async Task Signing_in_with_the_right_password_starts_a_session()
    {
        using var registering = _factory.CreateTestClient();
        var (id, email) = await registering.RegisterNewUserAsync();

        using var client = _factory.CreateTestClient();
        var response = await client.SignInAsync(email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(id, (await me.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Sign_in_failures_are_the_same_for_a_wrong_password_an_unknown_account_and_a_locked_account()
    {
        using var registering = _factory.CreateTestClient();
        var (_, email) = await registering.RegisterNewUserAsync();
        var responses = new List<(HttpStatusCode Status, string Body)>();

        async Task AttemptAsync(string address, string password)
        {
            using var client = _factory.CreateTestClient();
            var response = await client.SignInAsync(address, password);
            var body = await response.Content.ReadAsStringAsync(Ct);
            // The trace identifier legitimately differs between requests.
            var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body)!;
            json.Remove("traceId");
            responses.Add((response.StatusCode, JsonSerializer.Serialize(json)));
        }

        await AttemptAsync(email, "the wrong password, long enough");
        await AttemptAsync(TestClient.NewEmail(), TestClient.Password);
        await AttemptAsync("not an address", TestClient.Password);

        // Lock the account: five more wrong attempts, then the right password is refused as well.
        for (var i = 0; i < 5; i++)
        {
            await AttemptAsync(email, "the wrong password, long enough");
        }

        await AttemptAsync(email, TestClient.Password);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.Status));
        Assert.Single(responses.Select(r => r.Body).Distinct());
        Assert.Contains("invalid_credentials", responses[0].Body);
    }

    [Fact]
    public async Task Sign_in_without_credentials_is_a_validation_problem()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.PostAsync("/api/v1/auth/sign-in", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Signing_out_clears_the_session_cookie_and_the_session_no_longer_authenticates()
    {
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);

        var response = await client.SignOutAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains(client.LastSetCookies, c => c.StartsWith("Nexus.Auth=;", StringComparison.Ordinal) && c.Contains("expires=Thu, 01 Jan 1970", StringComparison.Ordinal));
        Assert.DoesNotContain("Nexus.Auth", client.Cookies.Keys);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Signing_out_without_a_session_succeeds()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.SignOutAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_copied_session_cookie_still_works_after_the_owner_signs_out_because_there_is_no_server_side_session()
    {
        // Recorded behaviour, not a goal: sign-out clears the browser's cookie but nothing on the server revokes a
        // copy of it. It stays valid until it expires or the security stamp changes. See the known limitations.
        using var client = _factory.CreateTestClient();
        await client.RegisterNewUserAsync();
        using var copy = client.CopyCookiesTo(_factory.CreateTestClient());

        await client.SignOutAsync();

        Assert.Equal(HttpStatusCode.OK, (await copy.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Registration_is_not_available_when_it_is_disabled()
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString) { RegistrationEnabled = false };
        using var client = factory.CreateTestClient();

        var response = await client.RegisterAsync(TestClient.NewEmail());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Production", null, HttpStatusCode.NotFound)]
    [InlineData("Staging", null, HttpStatusCode.NotFound)]
    [InlineData("Testing", null, HttpStatusCode.NotFound)]
    [InlineData("Development", null, HttpStatusCode.Created)]
    [InlineData("Production", true, HttpStatusCode.Created)]
    [InlineData("Development", false, HttpStatusCode.NotFound)]
    public async Task Registration_is_on_in_Development_and_off_elsewhere_unless_configured(string environment, bool? setting, HttpStatusCode expected)
    {
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString, environment) { RegistrationEnabled = setting };
        using var client = factory.CreateTestClient();

        var response = await client.RegisterAsync(TestClient.NewEmail());

        Assert.Equal(expected, response.StatusCode);
    }
}
