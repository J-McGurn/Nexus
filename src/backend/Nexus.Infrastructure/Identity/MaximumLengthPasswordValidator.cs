using Microsoft.AspNetCore.Identity;
using Nexus.Application.Identity;

namespace Nexus.Infrastructure.Identity;

/// <summary>
/// Identity has a minimum password length but no maximum, so this applies the maximum when a password is set.
/// The same constant is checked on the sign-in request. The password is only measured, never changed.
/// </summary>
public sealed class MaximumLengthPasswordValidator : IPasswordValidator<NexusUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<NexusUser> manager, NexusUser user, string? password)
    {
        if (password is not null && password.Length > PasswordPolicy.MaximumLength)
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = PasswordPolicy.TooLongCode,
                Description = PasswordPolicy.TooLongMessage,
            }));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}
