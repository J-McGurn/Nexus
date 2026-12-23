using System.Security.Claims;
using Nexus.Application.Ownership;

namespace Nexus.Api.Authentication;

/// <summary>
/// The current user, from the claims that the cookie handler validated for this request. This is the only place
/// that reads claims to find the user. A claim that is missing or not a non-empty <see cref="Guid"/> means there is no user.
/// Outside a request, the user is the one that background work was told to act for, if any.
/// </summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor, ActingOwner acting) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            if (accessor.HttpContext is not { } context)
            {
                return acting.UserId;
            }

            var principal = context.User;
            if (principal?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            return Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty
                ? id
                : null;
        }
    }
}
