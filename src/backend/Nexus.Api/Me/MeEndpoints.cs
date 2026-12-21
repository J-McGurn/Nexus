using Microsoft.AspNetCore.Identity;
using Nexus.Api.Authentication;
using Nexus.Api.Security;
using Nexus.Application.Ownership;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Me;

public static class MeEndpoints
{
    /// <summary>
    /// Maps the signed-in user's endpoints. Every one requires authentication and none takes a user identifier.
    /// The group of <c>/me</c> is returned so that the preferences endpoints share its rules.
    /// </summary>
    public static RouteGroupBuilder MapMeEndpoints(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        me.MapGet("", GetCurrentUserAsync)
            .WithName("GetCurrentUser")
            .WithSummary("The signed-in user.");

        return me;
    }

    private static async Task<IResult> GetCurrentUserAsync(ICurrentUser currentUser, UserManager<NexusUser> userManager)
    {
        var user = await userManager.FindByIdAsync(currentUser.GetRequiredUserId().ToString());
        if (user is null)
        {
            // The session belongs to an account that no longer exists.
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(new CurrentUserResponse(user.Id, user.Email!));
    }
}
