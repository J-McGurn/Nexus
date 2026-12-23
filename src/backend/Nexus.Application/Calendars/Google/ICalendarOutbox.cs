using Nexus.Application.Common;
using Nexus.Domain.Calendars;

namespace Nexus.Application.Calendars.Google;

/// <summary>Something the sync did that the user should know about.</summary>
public sealed record CalendarNotice(Guid Id, SyncNoticeKind Kind, string? Subject, DateTimeOffset CreatedUtc);

/// <summary>What became of the current user's changes to Google events, and what can be done about a refused one.</summary>
public interface ICalendarOutbox
{
    /// <summary>The notices not yet dismissed, newest first.</summary>
    Task<IReadOnlyList<CalendarNotice>> ListNoticesAsync(CancellationToken cancellationToken);

    Task<ServiceResult> DismissNoticeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Sends again the changes to an event that Google refused.</summary>
    Task<ServiceResult> RetryAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Gives up the changes to an event that Google does not hold: it is read from Google again.</summary>
    Task<ServiceResult> DiscardAsync(Guid eventId, CancellationToken cancellationToken);
}
