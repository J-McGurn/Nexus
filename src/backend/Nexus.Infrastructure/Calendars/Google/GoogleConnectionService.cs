using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Application.Calendars.Google;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// The current user's connection to Google, made with the authorisation code flow and PKCE. A connection is finished
/// only by the signed-in user who started it, in the browser that started it.
/// </summary>
public sealed class GoogleConnectionService(
    NexusDbContext db,
    ICurrentUser currentUser,
    TimeProvider time,
    IGoogleCalendarClient google,
    ITokenProtector protector,
    IOptions<CalendarPushOptions> push,
    ILogger<GoogleConnectionService> logger)
    : IGoogleConnectionService
{
    private const string Field = "authorisation";

    private bool Configured => google.IsConfigured && protector.IsConfigured;

    public async Task<GoogleConnectionStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var account = await AccountAsync(cancellationToken);
        var ownerId = currentUser.GetRequiredUserId();
        var unsent = await db.CalendarSyncOperations.CountAsync(
            o => o.OwnerId == ownerId && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed),
            cancellationToken);
        return new GoogleConnectionStatus(
            Configured,
            account?.Status switch
            {
                null => GoogleConnectionState.None,
                CalendarAccountStatus.Connected => GoogleConnectionState.Connected,
                _ => GoogleConnectionState.NeedsReconnection,
            },
            account?.AccountLabel,
            account?.LastSuccessfulSyncUtc,
            account?.LastErrorCode)
        {
            UnsentChanges = unsent,
        };
    }

    public async Task<ServiceResult<GoogleAuthorisationStart>> StartAsync(CancellationToken cancellationToken)
    {
        if (!Configured)
        {
            return new ServiceResult<GoogleAuthorisationStart>.Conflict(
                IGoogleConnectionService.NotConfiguredCode, "Google Calendar is not set up for this installation.");
        }

        if ((await AccountAsync(cancellationToken))?.Status == CalendarAccountStatus.Connected)
        {
            return new ServiceResult<GoogleAuthorisationStart>.Conflict(
                IGoogleConnectionService.AccountLimitCode, "A Google account is already connected. Disconnect it first.");
        }

        var ownerId = currentUser.GetRequiredUserId();
        // Only the newest attempt can be finished.
        await db.CalendarAuthorisations.Where(a => a.OwnerId == ownerId).ExecuteDeleteAsync(cancellationToken);

        var state = Token(32);
        var verifier = Token(64);
        db.CalendarAuthorisations.Add(CalendarAuthorisation.Start(
            ownerId, Hash(state), protector.Protect(verifier, ownerId, SecretPurpose.CodeVerifier), time.GetStorableUtcNow()));
        await db.SaveChangesAsync(cancellationToken);

        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return new ServiceResult<GoogleAuthorisationStart>.Ok(
            new GoogleAuthorisationStart(google.AuthorisationUrl(state, challenge), state));
    }

    public async Task<ServiceResult<GoogleConnectionStatus>> CompleteAsync(
        string? code, string? state, string? browserState, CancellationToken cancellationToken)
    {
        if (!Configured || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || string.IsNullOrEmpty(browserState)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(browserState)))
        {
            return Invalid(IGoogleConnectionService.FailedMessage);
        }

        var ownerId = currentUser.GetRequiredUserId();
        var now = time.GetStorableUtcNow();
        var hash = Hash(state);
        var pending = await db.CalendarAuthorisations.AsNoTracking()
            .SingleOrDefaultAsync(a => a.OwnerId == ownerId && a.StateHash == hash, cancellationToken);
        if (pending is null || pending.ConsumedUtc is not null || pending.ExpiresUtc <= now)
        {
            return Invalid(IGoogleConnectionService.FailedMessage);
        }

        // Taken in one statement, so that two requests with the same state cannot both go on.
        var taken = await db.CalendarAuthorisations
            .Where(a => a.OwnerId == ownerId && a.Id == pending.Id && a.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.ConsumedUtc, now), cancellationToken);
        if (taken == 0)
        {
            return Invalid(IGoogleConnectionService.FailedMessage);
        }

        GoogleTokens tokens;
        IReadOnlyList<GoogleCalendarEntry> calendars;
        try
        {
            var verifier = protector.Unprotect(pending.CodeVerifier, ownerId, SecretPurpose.CodeVerifier);
            tokens = await google.ExchangeCodeAsync(code, verifier, cancellationToken);
            if (GoogleScopes.All.Except(tokens.Scopes).Any())
            {
                // Nothing is kept of a partial grant.
                await RevokeQuietlyAsync(tokens.RefreshToken ?? tokens.AccessToken, cancellationToken);
                return Invalid(IGoogleConnectionService.ScopeMissingMessage);
            }

            if (tokens.RefreshToken is null)
            {
                return Invalid(IGoogleConnectionService.FailedMessage);
            }

            calendars = await google.ListCalendarsAsync(tokens.AccessToken, cancellationToken);
        }
        catch (Exception exception) when (exception is GoogleApiException or SecretUnreadableException)
        {
            return Invalid(IGoogleConnectionService.FailedMessage);
        }

        var account = await db.CalendarAccounts
            .SingleOrDefaultAsync(a => a.OwnerId == ownerId && a.Provider == CalendarProvider.Google, cancellationToken);
        if (account?.Status == CalendarAccountStatus.Connected)
        {
            return new ServiceResult<GoogleConnectionStatus>.Conflict(
                IGoogleConnectionService.AccountLimitCode, "A Google account is already connected. Disconnect it first.");
        }

        var primary = calendars.FirstOrDefault(c => c.Primary);
        var label = primary?.Name ?? "Google account";
        var refreshToken = protector.Protect(tokens.RefreshToken, ownerId, SecretPurpose.RefreshToken);
        if (account is null)
        {
            account = CalendarAccount.Connect(ownerId, label, tokens.Scopes, refreshToken, now);
            db.CalendarAccounts.Add(account);
        }
        else
        {
            await ForgetAnotherAccountAsync(account.Id, primary?.Id, cancellationToken);
            account.Reconnect(label, tokens.Scopes, refreshToken, now);
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            await GoogleCalendarList.ApplyAsync(db, ownerId, account.Id, calendars, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return new ServiceResult<GoogleConnectionStatus>.Ok(await GetStatusAsync(cancellationToken));
    }

    public async Task<ServiceResult<GoogleConnectionStatus>> RequestSyncAsync(CancellationToken cancellationToken)
    {
        var account = await AccountAsync(cancellationToken);
        if (account is null)
        {
            return new ServiceResult<GoogleConnectionStatus>.NotFound();
        }

        if (account.Status != CalendarAccountStatus.Connected)
        {
            return new ServiceResult<GoogleConnectionStatus>.Conflict(
                IGoogleConnectionService.ReauthorisationCode, "Google needs to be connected again before it can be read.");
        }

        var ownerId = currentUser.GetRequiredUserId();
        var now = time.GetStorableUtcNow();
        await db.CalendarAccounts
            .Where(a => a.OwnerId == ownerId && a.Id == account.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.NextSyncUtc, now), cancellationToken);
        return new ServiceResult<GoogleConnectionStatus>.Ok(await GetStatusAsync(cancellationToken));
    }

    public async Task<ServiceResult<GoogleConnectionStatus>> DisconnectAsync(bool? confirm, CancellationToken cancellationToken)
    {
        if (confirm != true)
        {
            return new ServiceResult<GoogleConnectionStatus>.Invalid(
                new Dictionary<string, string[]> { ["confirm"] = ["Confirm that Google is to be disconnected."] });
        }

        var ownerId = currentUser.GetRequiredUserId();
        var account = await db.CalendarAccounts
            .SingleOrDefaultAsync(a => a.OwnerId == ownerId && a.Provider == CalendarProvider.Google, cancellationToken);
        if (account is null)
        {
            return new ServiceResult<GoogleConnectionStatus>.NotFound();
        }

        // Best effort: the local token is removed whatever Google answers, or if it can no longer be read.
        if (protector.IsConfigured)
        {
            try
            {
                var refreshToken = protector.Unprotect(account.RefreshToken, ownerId, SecretPurpose.RefreshToken);
                // Channels are stopped while the grant still allows it.
                await StopChannelsAsync(account.Id, refreshToken, cancellationToken);
                await RevokeQuietlyAsync(refreshToken, cancellationToken);
            }
            catch (SecretUnreadableException)
            {
            }
        }

        // The account takes its calendars, their events and their sync state with it.
        db.CalendarAccounts.Remove(account);
        await db.SaveChangesAsync(cancellationToken);
        await db.CalendarAuthorisations.Where(a => a.OwnerId == ownerId).ExecuteDeleteAsync(cancellationToken);
        return new ServiceResult<GoogleConnectionStatus>.Ok(await GetStatusAsync(cancellationToken));
    }

    /// <summary>
    /// A connection made again keeps the choices of the calendars. Every calendar is then read in full. When it is a
    /// different Google account, nothing of the old one is kept.
    /// </summary>
    private async Task ForgetAnotherAccountAsync(Guid accountId, string? primaryId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var calendars = await db.Calendars
            .Where(c => c.OwnerId == ownerId && c.AccountId == accountId)
            .ToListAsync(cancellationToken);
        if (calendars.All(c => c.ExternalCalendarId != primaryId))
        {
            db.Calendars.RemoveRange(calendars);
            return;
        }

        var states = await db.ExternalCalendarSyncStates.Where(s => s.OwnerId == ownerId).ToListAsync(cancellationToken);
        states.ForEach(state => state.Restart());
    }

    private async Task StopChannelsAsync(Guid accountId, string refreshToken, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var channels = await (
                from state in db.ExternalCalendarSyncStates.AsNoTracking()
                join calendar in db.Calendars on state.CalendarId equals calendar.Id
                where state.OwnerId == ownerId && calendar.AccountId == accountId && state.ChannelId != null
                select new { Id = state.ChannelId!, Resource = state.ChannelResourceId! })
            .ToListAsync(cancellationToken);
        if (channels.Count == 0)
        {
            return;
        }

        string accessToken;
        try
        {
            accessToken = await google.RefreshAccessTokenAsync(refreshToken, cancellationToken);
        }
        catch (GoogleApiException)
        {
            // The channels end by themselves.
            return;
        }

        var keeper = new GoogleChannels(db, time, google, push.Value, logger, ownerId, accessToken);
        foreach (var channel in channels)
        {
            await keeper.StopAsync(channel.Id, channel.Resource, cancellationToken);
        }
    }

    private async Task RevokeQuietlyAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            await google.RevokeAsync(token, cancellationToken);
        }
        catch (GoogleApiException)
        {
            // Nothing was stored. The grant lapses, or the user removes it at Google.
        }
    }

    private Task<CalendarAccount?> AccountAsync(CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.CalendarAccounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.OwnerId == ownerId && a.Provider == CalendarProvider.Google, cancellationToken);
    }

    private static ServiceResult<GoogleConnectionStatus> Invalid(string message) =>
        new ServiceResult<GoogleConnectionStatus>.Invalid(new Dictionary<string, string[]> { [Field] = [message] });

    private static string Token(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
