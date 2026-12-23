using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

/// <summary>One of a user's calendars, with how it is shown.</summary>
public sealed class NexusCalendar : IOwnedByUser
{
    public const int NameMaxLength = 120;
    public const int ExternalIdMaxLength = 1024;
    public const int AccessRoleMaxLength = 32;

    /// <summary>The access roles of a provider that allow events to be changed.</summary>
    private static readonly string[] WritableRoles = ["owner", "writer", "writerWithoutPrivateAccess"];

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

    /// <summary>The connected account of a Google calendar. Null for the NEXUS calendars.</summary>
    public Guid? AccountId { get; private set; }

    public string? ExternalCalendarId { get; private set; }

    /// <summary>Whether a Google calendar is shown and synchronised. The NEXUS calendars always are.</summary>
    public bool IsSelected { get; private set; }

    /// <summary>Whether NEXUS may change the calendar's events.</summary>
    public bool CanModify { get; private set; }

    public string? AccessRole { get; private set; }

    public static bool RoleAllowsChanges(string? accessRole) => WritableRoles.Contains(accessRole);

    /// <summary>A calendar of a connected account, not yet chosen to be shown.</summary>
    public static NexusCalendar CreateExternal(
        Guid ownerId,
        Guid accountId,
        string externalId,
        string name,
        string accessRole,
        string colourKey,
        int sortOrder,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        return new NexusCalendar
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            AccountId = accountId,
            ExternalCalendarId = externalId,
            Kind = CalendarKind.Google,
            Name = name,
            AccessRole = accessRole,
            CanModify = RoleAllowsChanges(accessRole),
            ColourKey = colourKey,
            IsVisible = true,
            IsSelected = false,
            SortOrder = sortOrder,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
    }

    /// <summary>Takes the name and access role that the provider now gives.</summary>
    public void Describe(string name, string accessRole, DateTimeOffset now)
    {
        if (name == Name && accessRole == AccessRole)
        {
            return;
        }

        Name = name;
        AccessRole = accessRole;
        // A calendar that can no longer be written to cannot stay changeable, and one that now can becomes so.
        CanModify = RoleAllowsChanges(accessRole);
        UpdatedUtc = now;
    }

    /// <summary>Whether NEXUS may change the events of a calendar whose role allows it.</summary>
    public void Allow(bool modification, DateTimeOffset now)
    {
        if (Kind != CalendarKind.Google || (modification && !RoleAllowsChanges(AccessRole!)))
        {
            throw new InvalidOperationException("This calendar cannot be made changeable.");
        }

        if (CanModify == modification)
        {
            return;
        }

        CanModify = modification;
        UpdatedUtc = now;
    }

    public void Select(bool selected, DateTimeOffset now)
    {
        if (Kind != CalendarKind.Google)
        {
            throw new InvalidOperationException("Only a calendar of a connected account can be chosen.");
        }

        if (IsSelected == selected)
        {
            return;
        }

        IsSelected = selected;
        UpdatedUtc = now;
    }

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
            IsSelected = true,
            CanModify = kind == CalendarKind.Personal,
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
