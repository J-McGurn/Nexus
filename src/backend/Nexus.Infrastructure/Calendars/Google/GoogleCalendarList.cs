using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Brings the current user's mirrored calendars into line with what an account lists. A new calendar is not chosen
/// until the user chooses it, and one that is no longer listed loses its events and stays, marked unavailable.
/// </summary>
internal static class GoogleCalendarList
{
    public static async Task ApplyAsync(
        NexusDbContext db,
        Guid ownerId,
        Guid accountId,
        IReadOnlyList<GoogleCalendarEntry> listed,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var calendars = await db.Calendars.Where(c => c.OwnerId == ownerId).ToListAsync(cancellationToken);
        var states = await db.ExternalCalendarSyncStates.Where(s => s.OwnerId == ownerId).ToListAsync(cancellationToken);
        var mirrored = calendars
            .Where(c => c.AccountId == accountId)
            .ToDictionary(c => c.ExternalCalendarId!, StringComparer.Ordinal);
        var order = calendars.Count == 0 ? 0 : calendars.Max(c => c.SortOrder);

        foreach (var entry in listed)
        {
            var name = Name(entry.Name);
            if (mirrored.TryGetValue(entry.Id, out var existing))
            {
                existing.Describe(name, entry.AccessRole, now);
                var state = states.SingleOrDefault(s => s.CalendarId == existing.Id);
                if (state?.Status == SyncStatus.Unavailable)
                {
                    state.Restart();
                    state.Failed(SyncStatus.Retrying, "calendar_returned", now);
                }

                continue;
            }

            // The first colour that no calendar uses, and then round again.
            var colour = CalendarColours.All.FirstOrDefault(key => calendars.All(c => c.ColourKey != key))
                ?? CalendarColours.All[calendars.Count % CalendarColours.All.Count];
            var created = NexusCalendar.CreateExternal(
                ownerId, accountId, entry.Id, name, entry.AccessRole, colour, order = Math.Min(order + 1, 1000), now);
            calendars.Add(created);
            db.Calendars.Add(created);
        }

        var known = listed.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in mirrored.Values.Where(c => !known.Contains(c.ExternalCalendarId!)))
        {
            var state = states.SingleOrDefault(s => s.CalendarId == gone.Id);
            if (state?.Status == SyncStatus.Unavailable)
            {
                continue;
            }

            if (state is null)
            {
                state = ExternalCalendarSyncState.For(ownerId, gone.Id);
                db.ExternalCalendarSyncStates.Add(state);
            }

            state.Restart();
            state.Failed(SyncStatus.Unavailable, "calendar_unavailable", now);
            db.CalendarSyncNotices.Add(CalendarSyncNotice.About(
                ownerId, SyncNoticeKind.CalendarUnavailable, gone.Id, gone.Name, now));
            db.CalendarSyncOperations.RemoveRange(await db.CalendarSyncOperations
                .Where(o => o.OwnerId == ownerId && o.CalendarId == gone.Id)
                .ToListAsync(cancellationToken));
            db.CalendarEvents.RemoveRange(await db.CalendarEvents
                .Where(e => e.OwnerId == ownerId && e.CalendarId == gone.Id)
                .ToListAsync(cancellationToken));
        }
    }

    private static string Name(string value)
    {
        var name = new string([.. value.Where(c => !char.IsControl(c))]).Trim();
        if (name.Length == 0)
        {
            return "Google calendar";
        }

        return name.Length > NexusCalendar.NameMaxLength ? name[..NexusCalendar.NameMaxLength] : name;
    }
}
