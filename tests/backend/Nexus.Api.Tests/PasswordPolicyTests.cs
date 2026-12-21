using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexus.Api.Tests.Support;
using Nexus.Application.Identity;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Tests;

/// <summary>The password policy: 12 to 128 characters, no composition rules, never truncated, same maximum at sign-in.</summary>
public sealed class PasswordPolicyTests : IDisposable
{
    private readonly CountingPasswordHasher _hasher = new();
    private readonly NexusApiFactory _factory;

    public PasswordPolicyTests()
    {
        _factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services =>
            {
                services.RemoveAll<IPasswordHasher<NexusUser>>();
                services.AddSingleton<IPasswordHasher<NexusUser>>(_hasher);
            },
        };
    }

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_limits_are_one_named_constant_each()
    {
        Assert.Equal(12, PasswordPolicy.MinimumLength);
        Assert.Equal(128, PasswordPolicy.MaximumLength);
    }

    [Fact]
    public async Task Eleven_characters_are_rejected_naming_the_rule_without_echoing_the_password()
    {
        using var client = _factory.CreateTestClient();
        var password = new string('a', 11);

        var response = await client.RegisterAsync(TestClient.NewEmail(), password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("at least 12 characters", body);
        Assert.DoesNotContain(password, body);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(40)]
    [InlineData(128)]
    public async Task Twelve_to_128_lower_case_letters_are_accepted_and_can_sign_in(int length)
    {
        // Lower-case letters only: no digit, upper-case or symbol is required.
        var password = new string('q', length);
        using var client = _factory.CreateTestClient();
        var email = TestClient.NewEmail();

        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(email, password)).StatusCode);

        using var again = _factory.CreateTestClient();
        Assert.Equal(HttpStatusCode.OK, (await again.SignInAsync(email, password)).StatusCode);
    }

    [Fact]
    public async Task Symbols_only_are_accepted_because_there_are_no_composition_rules()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.RegisterAsync(TestClient.NewEmail(), "!!!!!!!!!!!!");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_password_of_only_white_space_is_rejected_as_blank_because_Identity_treats_it_as_empty()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.RegisterAsync(TestClient.NewEmail(), "            ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("cannot be blank", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task One_hundred_and_twenty_nine_characters_are_rejected_at_registration()
    {
        using var client = _factory.CreateTestClient();
        var password = new string('a', 129);

        var response = await client.RegisterAsync(TestClient.NewEmail(), password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("at most 128 characters", body);
        Assert.DoesNotContain(password, body);
    }

    [Fact]
    public async Task One_hundred_and_twenty_nine_characters_are_rejected_at_sign_in_before_the_hasher_or_user_store_is_used()
    {
        using var registering = _factory.CreateTestClient();
        var (_, email) = await registering.RegisterNewUserAsync();
        var hashesBefore = _hasher.Calls;
        var password = new string('a', 129);

        using var client = _factory.CreateTestClient();
        var known = await client.SignInAsync(email, password);
        var unknown = await client.SignInAsync(TestClient.NewEmail(), password);

        // The same validation problem whether or not the account exists, and no hashing happened.
        Assert.Equal(HttpStatusCode.BadRequest, known.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var body = await known.Content.ReadAsStringAsync(Ct);
        Assert.Contains("at most 128 characters", body);
        Assert.DoesNotContain(password, body);
        Assert.Equal(hashesBefore, _hasher.Calls);
    }

    [Fact]
    public async Task A_password_that_differs_only_in_its_last_character_does_not_sign_in_so_nothing_is_truncated()
    {
        var password = new string('a', 127) + "b";
        using var registering = _factory.CreateTestClient();
        var email = TestClient.NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await registering.RegisterAsync(email, password)).StatusCode);

        using var client = _factory.CreateTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SignInAsync(email, new string('a', 127) + "c")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SignInAsync(email, new string('a', 128))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SignInAsync(email, password)).StatusCode);
    }

    [Fact]
    public async Task Leading_and_trailing_spaces_are_part_of_the_password()
    {
        var password = "  spaces are kept as typed  ";
        using var registering = _factory.CreateTestClient();
        var email = TestClient.NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await registering.RegisterAsync(email, password)).StatusCode);

        using var client = _factory.CreateTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SignInAsync(email, password.Trim())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SignInAsync(email, password)).StatusCode);
    }

    [Fact]
    public async Task Length_is_counted_in_utf16_code_units()
    {
        // 64 emoji are 128 code units (accepted). 65 are 130 (rejected).
        var accepted = string.Concat(Enumerable.Repeat("\U0001F600", 64));
        var rejected = string.Concat(Enumerable.Repeat("\U0001F600", 65));
        using var client = _factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(TestClient.NewEmail(), accepted)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RegisterAsync(TestClient.NewEmail(), rejected)).StatusCode);
    }

    [Fact]
    public async Task Registering_with_a_missing_password_names_the_minimum_rule()
    {
        using var client = _factory.CreateTestClient();

        var response = await client.PostAsync("/api/v1/auth/register", new { email = TestClient.NewEmail() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("password", out _));
    }

    private sealed class CountingPasswordHasher : IPasswordHasher<NexusUser>
    {
        private readonly PasswordHasher<NexusUser> _inner = new();
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public string HashPassword(NexusUser user, string password)
        {
            Interlocked.Increment(ref _calls);
            return _inner.HashPassword(user, password);
        }

        public PasswordVerificationResult VerifyHashedPassword(NexusUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _calls);
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
