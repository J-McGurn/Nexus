namespace Nexus.Application.Identity;

/// <summary>Creates accounts. The address is stored unverified.</summary>
public interface IAccountRegistrar
{
    Task<RegistrationResult> RegisterAsync(string email, string password, CancellationToken cancellationToken);
}

/// <summary>The outcome of a registration. Exactly one of the shapes below applies.</summary>
public abstract record RegistrationResult
{
    /// <summary>The account was created.</summary>
    public sealed record Created(Guid UserId, string Email) : RegistrationResult;

    /// <summary>An account with this address already exists (accepted M3 limitation: this is revealed).</summary>
    public sealed record EmailTaken : RegistrationResult;

    /// <summary>The input broke a rule. Errors are keyed by field name and never contain the password.</summary>
    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : RegistrationResult;
}
