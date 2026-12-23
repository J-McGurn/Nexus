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

    /// <summary>One of the three calendars that every account has.</summary>
    public static NexusCalendar CreateSystem(Guid ownerId, CalendarKind kind, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A calendar needs an owner.", nameof(ownerId));
        }

        var (name, colour) = kind switch
        {
            CalendarKind.Personal => ("NEXUS Personal", "blue"),
            CalendarKind.Tasks => ("NEXUS Tasks", "teal"),
            CalendarKind.Projects => ("NEXUS Projects", "violet"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        return new NexusCalendar
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            Kind = kind,
            Name = name,
            ColourKey = colour,
            IsVisible = true,
            SortOrder = (int)kind,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
    }

    /// <summary>Changes how the calendar is shown. Returns whether anything changed.</summary>
    public bool Display(bool isVisible, string colourKey, int sortOrder, DateTimeOffset now)
    {
        if (!CalendarColours.All.Contains(colourKey))
        {
            throw new ArgumentException("The colour is not one of the presets.", nameof(colourKey));
        }

        if (isVisible == IsVisible && colourKey == ColourKey && sortOrder == SortOrder)
        {
            return false;
        }

        IsVisible = isVisible;
        ColourKey = colourKey;
        SortOrder = sortOrder;
        UpdatedUtc = now;
        return true;
    }
}
