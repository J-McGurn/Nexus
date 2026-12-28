using Nexus.Domain.Calendars;

namespace Nexus.Application.Calendars.Google;

/// <summary>What a secret is, which is bound into its encryption, so that one cannot be read as another.</summary>
public enum SecretPurpose
{
    RefreshToken,
    CodeVerifier,
}

/// <summary>
/// Encrypts the secrets of a connection under a key held outside the database. A secret is bound to its purpose and
/// its owner, so a stored value moved to another user's row cannot be decrypted there.
/// </summary>
public interface ITokenProtector
{
    /// <summary>False when no key is configured, and then nothing can be connected.</summary>
    bool IsConfigured { get; }

    /// <summary>The key that new secrets are encrypted under.</summary>
    string CurrentKeyId { get; }

    ProtectedSecret Protect(string secret, Guid ownerId, SecretPurpose purpose);

    /// <summary>Throws <see cref="SecretUnreadableException"/> when the key is missing or does not fit.</summary>
    string Unprotect(ProtectedSecret secret, Guid ownerId, SecretPurpose purpose);
}

public sealed class SecretUnreadableException(string message, Exception? inner = null) : Exception(message, inner);
