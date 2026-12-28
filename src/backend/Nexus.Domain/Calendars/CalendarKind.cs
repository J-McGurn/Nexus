namespace Nexus.Domain.Calendars;

/// <summary>
/// What a calendar holds. <see cref="Personal"/> holds events. <see cref="Tasks"/> and <see cref="Projects"/> hold no
/// rows of their own: their entries are read from task due dates and project target dates. <see cref="Google"/>
/// calendars mirror a calendar of a connected account; the other three every user has.
/// </summary>
public enum CalendarKind
{
    Personal,
    Tasks,
    Projects,
    Google,
}
