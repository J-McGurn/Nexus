using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Nexus.Application.Ownership;

namespace Nexus.Api.RateLimiting;

/// <summary>
/// A limit for each signed-in user. The framework's rate limiter runs before authentication here, so that it can
/// guard sign-in, and so cannot tell users apart: these limiters are applied by filters, which run before the body
/// of a request is read.
/// </summary>
public abstract class UserRateLimiter(RateLimitPolicyOptions settings) : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(
        userId => RateLimitPartition.GetFixedWindowLimiter(
            userId,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PermitLimit,
                Window = settings.Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            }));

    public async ValueTask<object?> LimitAsync(
        Guid userId, string detail, EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        using var lease = _limiter.AttemptAcquire(userId);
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
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" });
    }

    public void Dispose()
    {
        _limiter.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class UploadRateLimiter(IOptions<RateLimitingOptions> options) : UserRateLimiter(options.Value.Upload);

/// <summary>Asking to sync now, which calls Google.</summary>
public sealed class CalendarSyncRateLimiter(IOptions<RateLimitingOptions> options) : UserRateLimiter(options.Value.CalendarSync);

public sealed class UploadRateLimitFilter(UploadRateLimiter limiter, ICurrentUser currentUser) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        limiter.LimitAsync(currentUser.GetRequiredUserId(), "Too many uploads. Wait a while and try again.", context, next);
}

public sealed class CalendarSyncRateLimitFilter(CalendarSyncRateLimiter limiter, ICurrentUser currentUser) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        limiter.LimitAsync(
            currentUser.GetRequiredUserId(), "Google was asked for a moment ago. Wait a minute and try again.", context, next);
}
