namespace Nexus.Domain.Calendars;

/// <summary>What happened when a wall-clock time was placed in its zone.</summary>
public enum LocalTimeAdjustment
{
    None,

    /// <summary>The clocks went forward over the time, so it was moved on by the length of the gap.</summary>
    Skipped,

    /// <summary>The clocks went back, so the time happens twice. The earlier of the two instants was taken.</summary>
    Repeated,
}

/// <summary>A wall-clock time in a zone, and the instant it names.</summary>
public readonly record struct ZonedTime(DateTime Local, DateTimeOffset Utc, LocalTimeAdjustment Adjustment)
{
    /// <summary>
    /// Places a wall-clock time in a zone, following RFC 5545: a time that does not exist is read with the offset in
    /// force before the clocks went forward, and a time that happens twice is the first of the two.
    /// </summary>
    public static ZonedTime Resolve(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var before = local;
            do
            {
                before = before.AddMinutes(-15);
            }
            while (zone.IsInvalidTime(before));

            var instant = new DateTimeOffset(local, zone.GetUtcOffset(before)).ToUniversalTime();
            var shifted = TimeZoneInfo.ConvertTime(instant, zone).DateTime;
            return new ZonedTime(DateTime.SpecifyKind(shifted, DateTimeKind.Unspecified), instant, LocalTimeAdjustment.Skipped);
        }

        if (zone.IsAmbiguousTime(local))
        {
            // The larger offset is the earlier instant.
            var offset = zone.GetAmbiguousTimeOffsets(local).Max();
            return new ZonedTime(local, new DateTimeOffset(local, offset).ToUniversalTime(), LocalTimeAdjustment.Repeated);
        }

        return new ZonedTime(local, new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime(), LocalTimeAdjustment.None);
    }
}
