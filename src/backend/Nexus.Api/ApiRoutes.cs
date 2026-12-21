using Nexus.Api.Security;

namespace Nexus.Api;

public static class ApiRoutes
{
    public const string V1 = "/api/v1";

    /// <summary>
    /// The <c>/api/v1</c> group and the rules that every endpoint in it gets:
    /// <list type="bullet">
    /// <item><c>DisableCookieRedirect()</c>, so an unauthenticated or forbidden request is answered with 401 or 403 and
    /// never redirected to a login page. The framework detects API endpoints automatically, but misses minimal
    /// endpoints that return <c>Results.Ok(...)</c>, so the group states it explicitly.</item>
    /// <item>Antiforgery validation of every unsafe request.</item>
    /// </list>
    /// </summary>
    public static RouteGroupBuilder MapApiV1(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGroup(V1)
            .DisableCookieRedirect()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
}
