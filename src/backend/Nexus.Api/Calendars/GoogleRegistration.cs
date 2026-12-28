using Nexus.Application.Calendars.Google;
using Nexus.Infrastructure.Calendars.Google;

namespace Nexus.Api.Calendars;

public static class GoogleRegistration
{
    /// <summary>
    /// The Google client and its configuration. Without configuration the application runs, and says that Google
    /// is not set up.
    /// </summary>
    public static IServiceCollection AddNexusGoogleCalendar(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GoogleOptions>()
            .Bind(configuration.GetSection(GoogleOptions.SectionName))
            .Validate(o => o.IsValid(), "Google:Calendar needs a ClientId, a ClientSecret and an absolute RedirectUri, or none of them.")
            .ValidateOnStart();
        services.AddOptions<TokenKeyOptions>()
            .Bind(configuration.GetSection(TokenKeyOptions.SectionName))
            .Validate(o => o.IsValid(), "Calendar:TokenKeys needs keys of 32 bytes in base64, and Current naming one of them.")
            .ValidateOnStart();

        services.AddOptions<CalendarPushOptions>()
            .Bind(configuration.GetSection(CalendarPushOptions.SectionName))
            .Validate(o => o.IsValid(), "Calendar:Push needs an https NotificationUrl when it is enabled.")
            .ValidateOnStart();

        // Request logging would write calendar identifiers, which are usually email addresses, so it is removed.
        services.AddHttpClient<IGoogleCalendarClient, GoogleCalendarClient>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .RemoveAllLoggers();

        services.AddSingleton<CalendarSyncSignal>();
        services.AddSingleton<CalendarSyncRunner>();
        services.AddHostedService<CalendarSyncWorker>();
        return services;
    }
}
