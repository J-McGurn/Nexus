namespace Nexus.Domain.Calendars;

/// <summary>The colours a calendar can have. Each is a preset whose contrast the frontend's tokens are tested for.</summary>
public static class CalendarColours
{
    public const int KeyMaxLength = 16;

    public static readonly IReadOnlyList<string> All =
        ["blue", "teal", "violet", "rose", "amber", "green", "slate", "orange"];
}
