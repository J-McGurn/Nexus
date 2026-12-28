using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Nexus.Api.RateLimiting;

public static class RateLimitingExtensions
{
    public const string SignInPolicy = "sign-in";
    public const string RegistrationPolicy = "registration";
    public const string CalendarAuthorisationPolicy = "calendar-authorisation";
    public const string CalendarNotificationPolicy = "calendar-notification";

    /// <summary>
    /// Registers the built-in rate limiter for sign-in and registration, partitioned by client IP address, and the
    /// per-user limiter for uploads. The address is the connection's remote address. Forwarded headers are trusted
    /// only from proxies named in <c>ForwardedHeaders:KnownProxies</c> or <c>ForwardedHeaders:KnownNetworks</c>, and
    /// not at all otherwise.
    /// </summary>
    public static IServiceCollection AddNexusRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(
                options => IsValid(options.SignIn) && IsValid(options.Registration) && IsValid(options.Upload)
                    && IsValid(options.CalendarSync) && IsValid(options.CalendarNotification),
                "Each rate limit needs a permit limit of at least 1 and a window between 1 second and 1 day.")
            .ValidateOnStart();
        services.AddSingleton<UploadRateLimiter>();
        services.AddSingleton<CalendarSyncRateLimiter>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = WriteRejectionAsync;
            limiter.AddPolicy(SignInPolicy, context => Partition(context, SignInPolicy, o => o.SignIn));
            limiter.AddPolicy(RegistrationPolicy, context => Partition(context, RegistrationPolicy, o => o.Registration));
            // Starting a connection to another provider is limited as sign-in is.
            limiter.AddPolicy(
                CalendarAuthorisationPolicy, context => Partition(context, CalendarAuthorisationPolicy, o => o.SignIn));
            limiter.AddPolicy(
                CalendarNotificationPolicy,
                context => Partition(context, CalendarNotificationPolicy, o => o.CalendarNotification));
        });

        var knownProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        var knownNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
        if (knownProxies.Length > 0 || knownNetworks.Length > 0)
        {
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

                // Replace the defaults (loopback) so that only the configured proxies are trusted.
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var proxy in knownProxies)
                {
                    options.KnownProxies.Add(IPAddress.Parse(proxy));
                }

                foreach (var network in knownNetworks)
                {
                    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                }
            });
        }

        return services;
    }

    private static bool IsValid(RateLimitPolicyOptions policy) =>
        policy.PermitLimit >= 1 && policy.Window >= TimeSpan.FromSeconds(1) && policy.Window <= TimeSpan.FromDays(1);

    /// <summary>Applies forwarded headers only when trusted proxies are configured.</summary>
    public static WebApplication UseNexusForwardedHeaders(this WebApplication app)
    {
        var configured = app.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>()?.Length > 0
            || app.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>()?.Length > 0;
        if (configured)
        {
            app.UseForwardedHeaders();
        }

        return app;
    }

    private static RateLimitPartition<string> Partition(
        HttpContext context, string policy, Func<RateLimitingOptions, RateLimitPolicyOptions> select)
    {
        var settings = select(context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value);
        var address = context.Connection.RemoteIpAddress;
        if (address is { IsIPv4MappedToIPv6: true })
        {
            address = address.MapToIPv4();
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            $"{policy}:{address?.ToString() ?? "unknown"}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PermitLimit,
                Window = settings.Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context.HttpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = "Too many attempts. Wait a while and try again.",
                Extensions = { ["code"] = "rate_limited" },
            },
        });
    }
}
