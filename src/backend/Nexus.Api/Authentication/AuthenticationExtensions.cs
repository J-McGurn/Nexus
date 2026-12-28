using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Nexus.Application.Ownership;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Authentication;

public static class AuthenticationExtensions
{
    public const string AuthCookieName = "Nexus.Auth";
    public const string AntiforgeryCookieName = "Nexus.Antiforgery";
    public const string AntiforgeryHeaderName = "X-XSRF-TOKEN";

    /// <summary>Registers Identity's sign-in, the session cookie, antiforgery, authorization and the current user.</summary>
    public static IServiceCollection AddNexusAuthentication(this IServiceCollection services, IHostEnvironment environment)
    {
        // Secure everywhere except Development, where the API is served over plain HTTP on localhost.
        var securePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        // The user manager and stores are registered by AddInfrastructure. The sign-in manager needs the web framework.
        new IdentityBuilder(typeof(NexusUser), services).AddSignInManager();
        services.AddScoped<SessionSignIn>();

        services.AddHttpContextAccessor();
        services.AddScoped<ActingOwner>();
        services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies(cookies => cookies.ApplicationCookie!.Configure(options =>
            {
                options.Cookie.Name = AuthCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = securePolicy;
                options.ExpireTimeSpan = SessionLifetime.Sliding;
                options.SlidingExpiration = true;

                // Identity registers its own handler on this event to validate the security stamp. It is replaced
                // here by one that checks the absolute lifetime first and then calls Identity's, so both run.
                options.Events.OnValidatePrincipal = ValidateSessionAsync;
            }));

        // The cookie handler reads time from TimeProvider, so tests can move the clock.
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<TimeProvider>((options, timeProvider) => options.TimeProvider = timeProvider);

        services.AddAuthorization();

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AntiforgeryHeaderName;
            options.Cookie.Name = AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = securePolicy;
        });

        return services;
    }

    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var timeProvider = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
        if (!SessionLifetime.IsWithinAbsoluteLimit(context.Properties, timeProvider.GetUtcNow()))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        await SecurityStampValidator.ValidatePrincipalAsync(context);
    }
}
