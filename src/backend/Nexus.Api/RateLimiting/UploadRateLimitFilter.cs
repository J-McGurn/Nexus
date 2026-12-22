using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Nexus.Application.Ownership;

namespace Nexus.Api.RateLimiting;

/// <summary>
/// Limits uploads per signed-in user. The framework's rate limiter runs before authentication here, so that it can
/// guard sign-in, and so cannot tell users apart: this limiter is applied by a filter, which runs before the body of
/// an upload is read.
/// </summary>
public sealed class UploadRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter;

    public UploadRateLimiter(IOptions<RateLimitingOptions> options)
    {
        var settings = options.Value.Upload;
        _limiter = PartitionedRateLimiter.Create<Guid, Guid>(userId => RateLimitPartition.GetFixedWindowLimiter(
            userId,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PermitLimit,
                Window = settings.Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
    }

    public RateLimitLease Acquire(Guid userId) => _limiter.AttemptAcquire(userId);

    public void Dispose() => _limiter.Dispose();
}

public sealed class UploadRateLimitFilter(UploadRateLimiter limiter, ICurrentUser currentUser) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        using var lease = limiter.Acquire(currentUser.GetRequiredUserId());
        if (lease.IsAcquired)
        {
            return await next(context);
        }

        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many requests",
            detail: "Too many uploads. Wait a while and try again.",
            extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" });
    }
}
