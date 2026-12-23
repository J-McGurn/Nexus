namespace Nexus.Api.Common;

/// <summary>Problem Details answers that more than one endpoint gives about time zones.</summary>
public static class CalendarProblems
{
    public const string InvalidTimeZoneCode = "invalid_time_zone";
    public const string InvalidTimeZoneMessage = "The time zone must be an IANA name, such as Europe/London.";

    /// <summary>A validation problem that also carries the <c>invalid_time_zone</c> code.</summary>
    public static IResult InvalidTimeZone(IDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors, extensions: new Dictionary<string, object?> { ["code"] = InvalidTimeZoneCode });
}
