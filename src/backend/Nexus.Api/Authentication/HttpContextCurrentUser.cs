using System.Security.Claims;
using Nexus.Application.Ownership;

namespace Nexus.Api.Authentication;

/// <summary>
/// The current user, from the claims that the cookie handler validated for this request. This is the only place
/// that reads claims to find the user. A claim that is missing or not a non-empty <see cref="Guid"/> means there is no user.
/// </summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var principal = accessor.HttpContext?.User;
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
