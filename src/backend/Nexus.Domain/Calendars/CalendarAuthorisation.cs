using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

/// <summary>
/// A connection that has been started and not yet finished. Only a hash of its state value is kept, and its PKCE
/// code verifier is encrypted. It can be used once, and not for long.
/// </summary>
public sealed class CalendarAuthorisation : IOwnedByUser
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private CalendarAuthorisation()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public byte[] StateHash { get; private set; } = [];

    public byte[] CodeVerifierCiphertext { get; private set; } = [];

    public byte[] CodeVerifierNonce { get; private set; } = [];

    public string TokenKeyId { get; private set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset ExpiresUtc { get; private set; }

    public DateTimeOffset? ConsumedUtc { get; private set; }

    public ProtectedSecret CodeVerifier => new(CodeVerifierCiphertext, CodeVerifierNonce, TokenKeyId);

    public static CalendarAuthorisation Start(
        Guid ownerId, byte[] stateHash, ProtectedSecret codeVerifier, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("An authorisation needs an owner.", nameof(ownerId));
        }

        return new CalendarAuthorisation
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            StateHash = stateHash,
            CodeVerifierCiphertext = codeVerifier.Ciphertext,
            CodeVerifierNonce = codeVerifier.Nonce,
            TokenKeyId = codeVerifier.KeyId,
            CreatedUtc = now,
            ExpiresUtc = now + Lifetime,
        };
    }
}
