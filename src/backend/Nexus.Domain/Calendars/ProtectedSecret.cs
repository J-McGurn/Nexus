namespace Nexus.Domain.Calendars;

/// <summary>
/// A secret as it is stored: encrypted, with what is needed to decrypt it. <paramref name="KeyId"/> names the key,
/// which is held outside the database, so that keys can be replaced.
/// </summary>
public sealed record ProtectedSecret(byte[] Ciphertext, byte[] Nonce, string KeyId);
