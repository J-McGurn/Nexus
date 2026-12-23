using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Application.Calendars.Google;
using Nexus.Infrastructure.Calendars.Google;

namespace Nexus.Api.Tests.Support;

internal sealed record GoogleStatusDto(bool Configured, string State, string? AccountLabel, DateTimeOffset? LastSyncUtc, string? LastError);

internal sealed record AuthorisationDto(string AuthorisationUrl);

/// <summary>An application set up to talk to a fake Google, with test keys made for the run.</summary>
internal static class GoogleRequests
{
    public const string GooglePath = "/api/v1/calendar/google";

    private static readonly string TokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static NexusApiFactory Factory(FakeGoogle google, Action<IServiceCollection>? configure = null)
    {
        var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services =>
            {
                services.AddHttpClient<IGoogleCalendarClient, GoogleCalendarClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => google);
                configure?.Invoke(services);
            },
        };
        factory.Settings["Google:Calendar:ClientId"] = "test-client-id";
        factory.Settings["Google:Calendar:ClientSecret"] = "test-client-secret";
        factory.Settings["Google:Calendar:RedirectUri"] = "https://localhost/api/v1/calendar/google/callback";
        factory.Settings["Calendar:TokenKeys:Current"] = "test";
        factory.Settings["Calendar:TokenKeys:Keys:test"] = TokenKey;
        // Tests run the sync themselves, so that it happens when they say and for their own account only.
        factory.Settings["Calendar:Sync:Enabled"] = "false";
        return factory;
    }

    /// <summary>Starts a connection and consents to it, and returns the state Google would send back.</summary>
    public static async Task<string> StartAuthorisationAsync(this TestClient client, FakeGoogle google)
    {
        var started = await (await client.PostAsync($"{GooglePath}/authorisations")).ReadAsync<AuthorisationDto>();
        return google.Consent(started.AuthorisationUrl).State;
    }

    public static Task<HttpResponseMessage> CompleteAsync(this TestClient client, string state, string code = FakeGoogle.Code) =>
        client.PostAsync($"{GooglePath}/authorisations/complete", new { code, state });

    public static async Task<GoogleStatusDto> ConnectGoogleAsync(this TestClient client, FakeGoogle google) =>
        await (await client.CompleteAsync(await client.StartAuthorisationAsync(google))).ReadAsync<GoogleStatusDto>();

    public static async Task<string?> CodeAsync(this HttpResponseMessage response, HttpStatusCode expected) =>
        (await response.ReadAsync<JsonElement>(expected)).GetProperty("code").GetString();
}
