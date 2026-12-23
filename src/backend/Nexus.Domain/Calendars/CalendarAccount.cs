using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

public enum CalendarProvider
{
    Google,
}

public enum CalendarAccountStatus
{
    Connected,

    /// <summary>The provider no longer accepts the stored grant: the user has to connect again.</summary>
    NeedsReconnection,
}

/// <summary>
/// A user's connection to an external calendar provider. It holds the refresh token, encrypted, and what the
/// background sync needs to know: when the account is next due, and the lease that keeps two runs apart.
/// </summary>
public sealed class CalendarAccount : IOwnedByUser
{
    public const int LabelMaxLength = 254;
    public const int ErrorCodeMaxLength = 64;

    private CalendarAccount()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public CalendarProvider Provider { get; private set; }

    /// <summary>The name of the primary calendar, which is personal data and is never logged.</summary>
    public string AccountLabel { get; private set; } = string.Empty;

    public CalendarAccountStatus Status { get; private set; }

    public List<string> GrantedScopes { get; private set; } = [];

    public byte[] RefreshTokenCiphertext { get; private set; } = [];

    public byte[] RefreshTokenNonce { get; private set; } = [];

    public string TokenKeyId { get; private set; } = string.Empty;

    public DateTimeOffset ConnectedUtc { get; private set; }

    public DateTimeOffset? LastSuccessfulSyncUtc { get; private set; }

    public string? LastErrorCode { get; private set; }

    public DateTimeOffset? LastErrorUtc { get; private set; }

    /// <summary>When the background sync should next run for this account.</summary>
    public DateTimeOffset NextSyncUtc { get; private set; }

    public DateTimeOffset? LeaseUntilUtc { get; private set; }

    public ProtectedSecret RefreshToken => new(RefreshTokenCiphertext, RefreshTokenNonce, TokenKeyId);

    public static CalendarAccount Connect(
        Guid ownerId, string label, IEnumerable<string> scopes, ProtectedSecret refreshToken, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("An account needs an owner.", nameof(ownerId));
        }

        var account = new CalendarAccount
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            Provider = CalendarProvider.Google,
        };
        account.Reconnect(label, scopes, refreshToken, now);
        return account;
    }

    /// <summary>Takes a new grant, and makes the account due at once.</summary>
    public void Reconnect(string label, IEnumerable<string> scopes, ProtectedSecret refreshToken, DateTimeOffset now)
    {
        AccountLabel = label.Length > LabelMaxLength ? label[..LabelMaxLength] : label;
        GrantedScopes = [.. scopes];
        Store(refreshToken);
        Status = CalendarAccountStatus.Connected;
        ConnectedUtc = now;
        NextSyncUtc = now;
        LeaseUntilUtc = null;
        LastErrorCode = null;
        LastErrorUtc = null;
    }

    /// <summary>Replaces the stored form of the token, for example when it is encrypted again under a newer key.</summary>
    public void Store(ProtectedSecret refreshToken)
    {
        RefreshTokenCiphertext = refreshToken.Ciphertext;
        RefreshTokenNonce = refreshToken.Nonce;
        TokenKeyId = refreshToken.KeyId;
    }

    public void Synced(DateTimeOffset now, DateTimeOffset next)
    {
        LastSuccessfulSyncUtc = now;
        LastErrorCode = null;
        LastErrorUtc = null;
        NextSyncUtc = next;
    }

    public void Failed(string code, DateTimeOffset now, DateTimeOffset next)
    {
        LastErrorCode = code.Length > ErrorCodeMaxLength ? code[..ErrorCodeMaxLength] : code;
        LastErrorUtc = now;
        NextSyncUtc = next;
    }

    public void NeedsReconnection(string code, DateTimeOffset now)
    {
        Status = CalendarAccountStatus.NeedsReconnection;
        LastErrorCode = code;
        LastErrorUtc = now;
    }

    public void RequestSync(DateTimeOffset now) => NextSyncUtc = now;
}
