using Microsoft.AspNetCore.Antiforgery;

namespace Nexus.Api.Security;

/// <summary>
/// Validates the antiforgery token pair (cookie and <c>X-XSRF-TOKEN</c> header) on every unsafe request, including
/// anonymous registration and sign-in. The framework's antiforgery middleware only validates form posts, and these
/// endpoints exchange JSON, so this filter is applied to the whole API group. A token is bound to the identity it
/// was issued for, so the client must fetch a new one after signing in and out.
/// </summary>
public sealed class AntiforgeryEndpointFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public const string FailureCode = "antiforgery_token_invalid";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method)
            || context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AntiforgeryExemption>() is not null)
        {
            return await next(context);
        }

        if (!await antiforgery.IsRequestValidAsync(context.HttpContext))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The request could not be verified",
                detail: "The antiforgery token is missing or not valid. Fetch a new token and try again.",
                extensions: new Dictionary<string, object?> { ["code"] = FailureCode });
        }

        return await next(context);
    }
}

/// <summary>
/// Marks an endpoint that no browser calls and no cookie authorises, so that there is no token to check. It has its
/// own proof of who is calling. Only the Google notification endpoint is one.
/// </summary>
public sealed class AntiforgeryExemption;

/// <summary>Stops browsers and proxies from storing responses that belong to one user or one session.</summary>
public sealed class NoStoreEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }
}
