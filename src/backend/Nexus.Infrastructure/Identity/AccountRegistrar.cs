using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Nexus.Application.Identity;

namespace Nexus.Infrastructure.Identity;

public sealed class AccountRegistrar(UserManager<NexusUser> userManager) : IAccountRegistrar
{
    private const string UniqueViolation = PostgresErrorCodes.UniqueViolation;

    public async Task<RegistrationResult> RegisterAsync(string email, string password, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!EmailAddressRules.TryNormalise(email, out var address))
        {
            errors["email"] = ["Enter a valid email address."];
        }

        // Length is checked before the password reaches Identity. The password is never altered.
        if (string.IsNullOrWhiteSpace(password))
        {
            // Identity treats a password of only white space as empty, whatever its length. Say so accurately.
            errors["password"] = ["The password cannot be blank."];
        }
        else if (password.Length < PasswordPolicy.MinimumLength)
        {
            errors["password"] = [PasswordPolicy.TooShortMessage];
        }
        else if (password.Length > PasswordPolicy.MaximumLength)
        {
            errors["password"] = [PasswordPolicy.TooLongMessage];
        }

        if (errors.Count > 0)
        {
            return new RegistrationResult.Invalid(errors);
        }

        // The address is the user name. It is stored unverified: EmailConfirmed stays false.
        var user = new NexusUser { Id = Guid.CreateVersion7(), UserName = address, Email = address, EmailConfirmed = false };

        try
        {
            var result = await userManager.CreateAsync(user, password!);
            if (result.Succeeded)
            {
                return new RegistrationResult.Created(user.Id, address);
            }

            if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateUserName) or nameof(IdentityErrorDescriber.DuplicateEmail)))
            {
                return new RegistrationResult.EmailTaken();
            }

            return new RegistrationResult.Invalid(new Dictionary<string, string[]>
            {
                // Descriptions name the rule and never include the password.
                ["password"] = [.. result.Errors.Select(e => e.Description)],
            });
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // Two registrations of the same address can both pass the check above. The unique index decides.
            return new RegistrationResult.EmailTaken();
        }
    }
}
