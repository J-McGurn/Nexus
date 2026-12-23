using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

/// <summary>One of a user's calendars, with how it is shown.</summary>
public sealed class NexusCalendar : IOwnedByUser
{
    public const int NameMaxLength = 120;

    private NexusCalendar()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public CalendarKind Kind { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string ColourKey { get; private set; } = string.Empty;

    /// <summary>Whether the calendar's entries are shown. Hiding a calendar deletes nothing.</summary>
    public bool IsVisible { get; private set; }

    public int SortOrder { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }
}
