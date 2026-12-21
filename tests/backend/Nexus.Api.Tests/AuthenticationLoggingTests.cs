using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>Authentication events are logged, and credentials, tokens, cookies and addresses are not.</summary>
public sealed class AuthenticationLoggingTests
{
    [Fact]
    public async Task Sign_in_and_registration_log_events_without_credentials_tokens_cookies_or_email_addresses()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)),
        };
        using var client = factory.CreateTestClient();
        var email = TestClient.NewEmail();
        const string password = "a very distinctive password 4821";
        const string wrong = "a very wrong distinctive password 7733";

        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(email, password)).StatusCode);
        var tokenBeforeSignOut = await client.FetchTokenAsync();
        var cookies = client.Cookies.Values.ToList();
        await client.SignOutAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SignInAsync(email, wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SignInAsync(TestClient.NewEmail(), wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.RegisterAsync(email, password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SignInAsync(email, password)).StatusCode);

        var text = string.Join('\n', logs.Entries.Select(e =>
            $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));

        Assert.Contains("signed in", text);
        Assert.Contains("Sign-in failed", text);
        Assert.DoesNotContain(password, text);
        Assert.DoesNotContain(wrong, text);
        Assert.DoesNotContain(email, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(tokenBeforeSignOut, text);
        Assert.All(cookies, cookie => Assert.DoesNotContain(cookie, text));
    }
}
