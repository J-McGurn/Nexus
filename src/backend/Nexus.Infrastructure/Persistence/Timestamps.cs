namespace Nexus.Infrastructure.Persistence;

internal static class Timestamps
{
    /// <summary>
    /// The current instant in UTC, cut to the microsecond that PostgreSQL stores, so that the value an operation
    /// returns is the same value that a later read returns.
    /// </summary>
    public static DateTimeOffset GetStorableUtcNow(this TimeProvider time)
    {
        var now = time.GetUtcNow();
        return new DateTimeOffset(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
    }
}
