namespace Nexus.Domain.Calendars;

/// <summary>Where an event came from. The server sets it, never the client.</summary>
public enum EventOrigin
{
    Nexus,
    Google,
}
