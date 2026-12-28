namespace Nexus.Api.RateLimiting;

/// <summary>The rate limits for sign-in, registration and uploads. The defaults are the agreed ones, and configuration can override them.</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public RateLimitPolicyOptions SignIn { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) };

    public RateLimitPolicyOptions Registration { get; set; } = new() { PermitLimit = 5, Window = TimeSpan.FromHours(1) };

    /// <summary>Attachment uploads, per signed-in user.</summary>
    public RateLimitPolicyOptions Upload { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) };

    /// <summary>Asking to sync a calendar now, per signed-in user.</summary>
    public RateLimitPolicyOptions CalendarSync { get; set; } = new() { PermitLimit = 1, Window = TimeSpan.FromMinutes(1) };

    /// <summary>
    /// Google's notifications, per client address. Generous, because they all come from Google's few addresses.
    /// </summary>
    public RateLimitPolicyOptions CalendarNotification { get; set; } = new() { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) };
}

public sealed class RateLimitPolicyOptions
{
    /// <summary>Requests allowed in each window, per client address or per user. A request counts whether or not it succeeds.</summary>
    public int PermitLimit { get; set; }

    public TimeSpan Window { get; set; }
}
