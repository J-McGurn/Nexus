using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Authentication;

/// <summary>
/// The one place where a session starts. Every way of signing in, now and later (for example an external
/// provider), must go through here so that it records the start time that the absolute limit depends on.
/// </summary>
public sealed class SessionSignIn(SignInManager<NexusUser> signInManager, TimeProvider timeProvider)
{
    public async Task SignInAsync(NexusUser user)
    {
        var properties = new AuthenticationProperties { IsPersistent = true };
        SessionLifetime.MarkStarted(properties, timeProvider.GetUtcNow());
        await signInManager.SignInWithClaimsAsync(user, properties, additionalClaims: []);
    }
}
