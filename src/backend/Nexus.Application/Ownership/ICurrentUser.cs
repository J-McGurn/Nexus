namespace Nexus.Application.Ownership;

/// <summary>
/// The authenticated user of the current request. The API implements it from the validated claims, and no other
/// code reads claims or the HTTP context to find the user. It exposes the identifier only, whatever the sign-in method.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The identifier of the authenticated user, or null when there is none.</summary>
    Guid? UserId { get; }
}

public static class CurrentUserExtensions
{
    /// <summary>The identifier of the authenticated user. Fails when there is no authenticated user.</summary>
    public static Guid GetRequiredUserId(this ICurrentUser currentUser) =>
        currentUser.UserId ?? throw new NoCurrentUserException();
}

/// <summary>A use case needed the current user, and the request has none.</summary>
public sealed class NoCurrentUserException()
    : InvalidOperationException("This operation needs an authenticated user, and there is none.");

/// <summary>
/// An attempt to add, change or delete a record in a way that breaks the ownership rules, for example
/// changing the owner of a record or writing a record that belongs to another user.
/// </summary>
public sealed class OwnershipViolationException(string message) : InvalidOperationException(message);
