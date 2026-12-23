using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Nexus.Application.Calendars.Google;
using Nexus.Infrastructure.Calendars.Google;

namespace Nexus.Api.Tests;

/// <summary>How the secrets of a connection are encrypted. No database.</summary>
public sealed class TokenProtectorTests
{
    private const string Secret = "1//refresh-token-for-a-test";

    private static readonly string FirstKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static readonly string SecondKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static AesGcmTokenProtector Protector(string current, params (string Id, string Key)[] keys) =>
        new(Options.Create(new TokenKeyOptions { Current = current, Keys = keys.ToDictionary(k => k.Id, k => k.Key) }));

    [Fact]
    public void A_secret_comes_back_only_for_its_owner_and_purpose()
    {
        var protector = Protector("one", ("one", FirstKey));
        var owner = Guid.CreateVersion7();

        var stored = protector.Protect(Secret, owner, SecretPurpose.RefreshToken);

        Assert.Equal("one", stored.KeyId);
        Assert.DoesNotContain("refresh-token", System.Text.Encoding.UTF8.GetString(stored.Ciphertext), StringComparison.Ordinal);
        Assert.Equal(Secret, protector.Unprotect(stored, owner, SecretPurpose.RefreshToken));
        Assert.Throws<SecretUnreadableException>(() => protector.Unprotect(stored, Guid.CreateVersion7(), SecretPurpose.RefreshToken));
        Assert.Throws<SecretUnreadableException>(() => protector.Unprotect(stored, owner, SecretPurpose.CodeVerifier));
        // Each encryption has its own nonce.
        Assert.NotEqual(stored.Nonce, protector.Protect(Secret, owner, SecretPurpose.RefreshToken).Nonce);
    }

    [Fact]
    public void A_wrong_missing_or_altered_value_fails_closed()
    {
        var owner = Guid.CreateVersion7();
        var stored = Protector("one", ("one", FirstKey)).Protect(Secret, owner, SecretPurpose.RefreshToken);

        Assert.Throws<SecretUnreadableException>(
            () => Protector("one", ("one", SecondKey)).Unprotect(stored, owner, SecretPurpose.RefreshToken));
        Assert.Throws<SecretUnreadableException>(
            () => Protector("two", ("two", SecondKey)).Unprotect(stored, owner, SecretPurpose.RefreshToken));
        var altered = stored with { Ciphertext = [.. stored.Ciphertext.Select((b, i) => i == 0 ? (byte)(b ^ 1) : b)] };
        Assert.Throws<SecretUnreadableException>(
            () => Protector("one", ("one", FirstKey)).Unprotect(altered, owner, SecretPurpose.RefreshToken));
    }

    [Fact]
    public void A_newer_key_encrypts_new_secrets_and_older_ones_stay_readable()
    {
        var owner = Guid.CreateVersion7();
        var old = Protector("one", ("one", FirstKey)).Protect(Secret, owner, SecretPurpose.RefreshToken);
        var rotated = Protector("two", ("one", FirstKey), ("two", SecondKey));

        Assert.Equal(Secret, rotated.Unprotect(old, owner, SecretPurpose.RefreshToken));
        Assert.Equal("two", rotated.Protect(Secret, owner, SecretPurpose.RefreshToken).KeyId);
    }

    [Fact]
    public void Key_configuration_is_either_absent_or_complete()
    {
        bool Valid(string? current, params (string Id, string Key)[] keys) =>
            new TokenKeyOptions { Current = current, Keys = keys.ToDictionary(k => k.Id, k => k.Key) }.IsValid();

        Assert.True(Valid(null));
        Assert.True(Valid("one", ("one", FirstKey)));
        Assert.False(Valid("two", ("one", FirstKey)));
        Assert.False(Valid(null, ("one", FirstKey)));
        Assert.False(Valid("one", ("one", Convert.ToBase64String(new byte[16]))));
        Assert.False(Valid("one", ("one", "not base64")));
        Assert.False(Protector("one", ("one", FirstKey)) is { IsConfigured: false });
        Assert.False(new AesGcmTokenProtector(Options.Create(new TokenKeyOptions())).IsConfigured);
    }
}
