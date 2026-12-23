using Nexus.Application.Common;

namespace Nexus.Application.Calendars;

/// <summary>
/// The current user's calendars and events. The user is always the authenticated user from <c>ICurrentUser</c>, and
/// another user's calendar or event is reported as not found.
/// </summary>
public interface ICalendarService
{
    /// <summary>The calendars. The three NEXUS calendars are created the first time they are read.</summary>
    Task<IReadOnlyList<CalendarModel>> ListCalendarsAsync(CancellationToken cancellationToken);

    /// <summary>Changes how a calendar is shown. Needs the current version.</summary>
    Task<ServiceResult<CalendarModel>> UpdateCalendarAsync(
        Guid id, UpdateCalendarCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Everything between two instants: events, task due dates and project target dates. Hidden calendars are
    /// included, so that showing one needs no new request.
    /// </summary>
    Task<ServiceResult<CalendarItems>> ListItemsAsync(
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken);

    /// <summary>
    /// One event. For a series, <paramref name="occurrenceStart"/> asks for one occurrence; without it, the series
    /// itself is described.
    /// </summary>
    Task<ServiceResult<EventModel>> GetEventAsync(Guid id, DateTime? occurrenceStart, CancellationToken cancellationToken);

    Task<ServiceResult<EventModel>> CreateEventAsync(CreateEventCommand command, CancellationToken cancellationToken);

    Task<ServiceResult<EventModel>> UpdateEventAsync(
        Guid id, UpdateEventCommand command, CancellationToken cancellationToken);

    Task<ServiceResult<EventModel>> RescheduleEventAsync(
        Guid id, RescheduleEventCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes an event, or what <paramref name="target"/> names of a series. Needs the current version, so that an
    /// event that changed is not deleted unseen.
    /// </summary>
    Task<ServiceResult> DeleteEventAsync(Guid id, uint version, EditTarget target, CancellationToken cancellationToken);
}
