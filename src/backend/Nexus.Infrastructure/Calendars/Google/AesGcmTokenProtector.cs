using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// The keys for stored tokens, from <c>Calendar:TokenKeys</c>: each a base64 value of 32 bytes under an identifier,
/// and the identifier of the one to encrypt with. They are secrets, and belong in user secrets or the environment.
/// </summary>
public sealed class TokenKeyOptions
{
    public const string SectionName = "Calendar:TokenKeys";
    public const int KeyBytes = 32;
    public const int KeyIdMaxLength = 64;

    public string? Current { get; set; }

    public Dictionary<string, string> Keys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Whether nothing is configured, or what is configured is usable.</summary>
    public bool IsValid() =>
        (Current is null && Keys.Count == 0)
        || (Current is not null && Keys.ContainsKey(Current)
            && Keys.All(key => key.Key.Length is > 0 and <= KeyIdMaxLength && Decode(key.Value) is not null));

    internal static byte[]? Decode(string value)
    {
        var bytes = new byte[value.Length];
        return Convert.TryFromBase64String(value, bytes, out var written) && written == KeyBytes
            ? bytes[..KeyBytes]
            : null;
    }
}

/// <summary>AES-256-GCM. The ciphertext is followed by its 16-byte tag, and each secret has a random nonce.</summary>
public sealed class AesGcmTokenProtector(IOptions<TokenKeyOptions> options) : ITokenProtector
{
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    public bool IsConfigured => options.Value.Current is not null;

    public string CurrentKeyId => options.Value.Current ?? throw new InvalidOperationException("No token key is configured.");

    public ProtectedSecret Protect(string secret, Guid ownerId, SecretPurpose purpose)
    {
        var keyId = CurrentKeyId;
        using var aes = new AesGcm(Key(keyId), TagBytes);
        var plain = Encoding.UTF8.GetBytes(secret);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var sealedBytes = new byte[plain.Length + TagBytes];
        aes.Encrypt(nonce, plain, sealedBytes.AsSpan(0, plain.Length), sealedBytes.AsSpan(plain.Length), Bound(ownerId, purpose));
        CryptographicOperations.ZeroMemory(plain);
        return new ProtectedSecret(sealedBytes, nonce, keyId);
    }

    public string Unprotect(ProtectedSecret secret, Guid ownerId, SecretPurpose purpose)
    {
        if (secret.Ciphertext.Length < TagBytes || secret.Nonce.Length != NonceBytes)
        {
            throw new SecretUnreadableException("The stored secret is damaged.");
        }

        using var aes = new AesGcm(Key(secret.KeyId), TagBytes);
        var length = secret.Ciphertext.Length - TagBytes;
        var plain = new byte[length];
        try
        {
            aes.Decrypt(
                secret.Nonce, secret.Ciphertext.AsSpan(0, length), secret.Ciphertext.AsSpan(length), plain,
                Bound(ownerId, purpose));
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException exception)
        {
            throw new SecretUnreadableException("The stored secret could not be decrypted with its key.", exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private byte[] Key(string keyId) =>
        options.Value.Keys.TryGetValue(keyId, out var value) && TokenKeyOptions.Decode(value) is { } key
            ? key
            : throw new SecretUnreadableException($"The token key '{keyId}' is not configured.");

    private static byte[] Bound(Guid ownerId, SecretPurpose purpose) => Encoding.UTF8.GetBytes($"nexus:{purpose}:{ownerId:N}");
}
