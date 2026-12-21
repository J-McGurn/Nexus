namespace Nexus.Api.RateLimiting;

/// <summary>The rate limits for sign-in and registration. The defaults are the agreed ones, and configuration can override them.</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public RateLimitPolicyOptions SignIn { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) };

    public RateLimitPolicyOptions Registration { get; set; } = new() { PermitLimit = 5, Window = TimeSpan.FromHours(1) };
}

public sealed class RateLimitPolicyOptions
{
    /// <summary>Requests allowed per client address in each window. A request counts whether or not it succeeds.</summary>
    public int PermitLimit { get; set; }

    public TimeSpan Window { get; set; }
}
