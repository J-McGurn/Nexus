using Nexus.Application.Common;

namespace Nexus.Application.Calendars.Google;

/// <summary>A calendar of the connected account, with how it is chosen and how its sync is doing.</summary>
public sealed record GoogleCalendarModel(
    Guid CalendarId,
    string Name,
    string AccessRole,
    bool IsSelected,
    bool IsAvailable,
    string? SyncError,
    DateTimeOffset? LastSyncUtc,
    string Version)
{
    /// <summary>Whether NEXUS may change its events. Never for a calendar the user can only read.</summary>
    public bool CanModify { get; init; }
}

/// <summary>Which of the connected account's calendars are shown and synchronised.</summary>
public interface IGoogleCalendarSelection
{
    Task<IReadOnlyList<GoogleCalendarModel>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Chooses a calendar, or stops showing it, which removes its mirrored events from NEXUS and changes nothing at
    /// Google, or says whether NEXUS may change its events. Needs the calendar's current version.
    /// </summary>
    Task<ServiceResult<GoogleCalendarModel>> SelectAsync(
        Guid calendarId, bool? isSelected, bool? canModify, string? version, CancellationToken cancellationToken);
}

public enum SyncOutcome
{
    Completed,

    /// <summary>Some calendar could not be read. What was read before stays, and it is tried again.</summary>
    Failed,

    /// <summary>There is nothing to do: no connected account, or another run holds it.</summary>
    Skipped,
    NeedsReconnection,
}

/// <summary>Reads what changed at Google into the current user's mirrored calendars.</summary>
public interface ICalendarSyncEngine
{
    Task<SyncOutcome> SyncAccountAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Makes the current user's account due at once, as after a notification of change.</summary>
    Task MakeDueAsync(Guid accountId, CancellationToken cancellationToken);
}
