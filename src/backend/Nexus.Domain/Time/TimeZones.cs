namespace Nexus.Domain.Time;

/// <summary>
/// The IANA time zones that the runtime knows. NEXUS stores a zone by its IANA name, never by a Windows name or an
/// offset, so that daylight saving time can be worked out for any date.
/// </summary>
public static class TimeZones
{
    public const int IdentifierMaxLength = 64;

    /// <summary>
    /// The zone with this IANA name, written exactly. The runtime may or may not find a name written in another case,
    /// depending on what it has already loaded, so such a name is always refused.
    /// </summary>
    public static bool TryFind(string? identifier, out TimeZoneInfo zone)
    {
        if (!string.IsNullOrWhiteSpace(identifier)
            && identifier.Length <= IdentifierMaxLength
            && TimeZoneInfo.TryFindSystemTimeZoneById(identifier, out var found)
            && found.HasIanaId
            && string.Equals(found.Id, identifier, StringComparison.Ordinal))
        {
            zone = found;
            return true;
        }

        zone = TimeZoneInfo.Utc;
        return false;
    }
}
