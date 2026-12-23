using Nexus.Application.Common;

namespace Nexus.Application.Calendars.Google;

public enum GoogleConnectionState
{
    None,
    Connected,
    NeedsReconnection,
}

/// <param name="Configured">Whether this installation is set up to connect to Google at all.</param>
public sealed record GoogleConnectionStatus(
    bool Configured,
    GoogleConnectionState State,
    string? AccountLabel,
    DateTimeOffset? LastSyncUtc,
    string? LastErrorCode)
{
    /// <summary>Changes made here that Google does not hold yet. Disconnecting loses them.</summary>
    public int UnsentChanges { get; init; }
}

/// <summary>Where to send the browser, and the state value that binds this connection to it.</summary>
public sealed record GoogleAuthorisationStart(Uri Url, string State);

/// <summary>The current user's connection to Google.</summary>
public interface IGoogleConnectionService
{
    public const string NotConfiguredCode = "google_not_configured";
    public const string AccountLimitCode = "google_account_limit";
    public const string ReauthorisationCode = "google_reauthorisation_required";

    public const string FailedMessage = "Google could not be connected. Start again from Calendar settings.";
    public const string ScopeMissingMessage =
        "NEXUS needs both permissions to work. Nothing was connected. Start again and leave both ticked.";

    Task<GoogleConnectionStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task<ServiceResult<GoogleAuthorisationStart>> StartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Finishes a connection that the same signed-in user started in the same browser: <paramref name="state"/> is
    /// what Google sent back, and <paramref name="browserState"/> what the browser kept.
    /// </summary>
    Task<ServiceResult<GoogleConnectionStatus>> CompleteAsync(
        string? code, string? state, string? browserState, CancellationToken cancellationToken);

    /// <summary>Makes the connected account due for a sync at once.</summary>
    Task<ServiceResult<GoogleConnectionStatus>> RequestSyncAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws the grant at Google, and removes the account and everything mirrored from it. Nothing at Google is
    /// changed, and nothing made in NEXUS is touched.
    /// </summary>
    Task<ServiceResult<GoogleConnectionStatus>> DisconnectAsync(bool? confirm, CancellationToken cancellationToken);
}
