using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Ownership;
using Nexus.Infrastructure.Calendars.Google;

namespace Nexus.Api.Tests.Support;

internal sealed record GoogleStatusDto(
    bool Configured, string State, string? AccountLabel, DateTimeOffset? LastSyncUtc, string? LastError, int UnsentChanges);

internal sealed record AuthorisationDto(string AuthorisationUrl);

internal sealed record GoogleCalendarDto(
    Guid CalendarId,
    string Name,
    string AccessRole,
    bool IsSelected,
    bool IsAvailable,
    string? SyncError,
    DateTimeOffset? LastSyncUtc,
    string Version,
    bool CanModify);

internal sealed record NoticeDto(Guid Id, string Kind, string? Subject, DateTimeOffset CreatedUtc);

internal sealed record NoticeListDto(List<NoticeDto> Notices);

internal sealed record GoogleCalendarListDto(List<GoogleCalendarDto> Calendars);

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

    public static async Task<List<GoogleCalendarDto>> GoogleCalendarsAsync(this TestClient client) =>
        (await (await client.GetAsync($"{GooglePath}/calendars")).ReadAsync<GoogleCalendarListDto>()).Calendars;

    /// <summary>Chooses, or stops showing, the calendar of this name.</summary>
    public static async Task<GoogleCalendarDto> SelectGoogleCalendarAsync(this TestClient client, string name, bool selected = true)
    {
        var calendar = (await client.GoogleCalendarsAsync()).Single(c => c.Name == name);
        return await (await client.PutAsync(
                $"{GooglePath}/calendars/{calendar.CalendarId}", new { isSelected = selected, version = calendar.Version }))
            .ReadAsync<GoogleCalendarDto>();
    }

    public static async Task<GoogleCalendarDto> AllowChangesAsync(this TestClient client, string name, bool allowed)
    {
        var calendar = (await client.GoogleCalendarsAsync()).Single(c => c.Name == name);
        return await (await client.PutAsync(
                $"{GooglePath}/calendars/{calendar.CalendarId}", new { canModify = allowed, version = calendar.Version }))
            .ReadAsync<GoogleCalendarDto>();
    }

    public static async Task<List<NoticeDto>> NoticesAsync(this TestClient client) =>
        (await (await client.GetAsync("/api/v1/calendar/notices")).ReadAsync<NoticeListDto>()).Notices;

    /// <summary>One run of the sync for this user, in a scope of its own, as the background worker makes it.</summary>
    public static async Task<SyncOutcome> SyncAsync(this NexusApiFactory factory, Guid ownerId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ActingOwner>().ActAs(ownerId);
        var accountId = (Guid)(await Sql.ScalarAsync("""SELECT "Id" FROM "CalendarAccounts" WHERE "OwnerId" = $1""", ownerId))!;
        return await scope.ServiceProvider.GetRequiredService<ICalendarSyncEngine>().SyncAccountAsync(accountId, Ct);
    }

    public static async Task<string?> CodeAsync(this HttpResponseMessage response, HttpStatusCode expected) =>
        (await response.ReadAsync<JsonElement>(expected)).GetProperty("code").GetString();
}
