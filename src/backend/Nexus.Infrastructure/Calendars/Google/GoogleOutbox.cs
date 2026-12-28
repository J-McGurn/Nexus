using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>
/// Writes down what a change in a Google calendar has to do at Google. It reads the changes that are about to be
/// saved, so that whatever made them, one event or a whole series, the outbox says the same as the database, and both
/// are saved in one transaction.
/// </summary>
internal static class GoogleOutbox
{
    private static readonly string[] ScheduleProperties =
    [
        nameof(CalendarEvent.IsAllDay), nameof(CalendarEvent.StartDate), nameof(CalendarEvent.EndDate),
        nameof(CalendarEvent.StartLocal), nameof(CalendarEvent.EndLocal), nameof(CalendarEvent.TimeZoneId),
    ];

    public static async Task RecordAsync(
        NexusDbContext db, NexusCalendar calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ChangeTracker.DetectChanges();
        var ownerId = calendar.OwnerId;
        var entries = db.ChangeTracker.Entries<CalendarEvent>()
            .Where(e => e.Entity.CalendarId == calendar.Id && e.State is not (EntityState.Unchanged or EntityState.Detached))
            .ToList();
        var waiting = await db.CalendarSyncOperations
            .Where(o => o.OwnerId == ownerId && o.CalendarId == calendar.Id
                && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed))
            .ToListAsync(cancellationToken);

        void Queue(SyncOperationKind kind, CalendarEvent row, SyncFields fields, string? after) =>
            db.CalendarSyncOperations.Add(CalendarSyncOperation.Queue(
                ownerId, calendar.AccountId!.Value, calendar.Id, kind, row, fields, after, now));

        var series = entries.Where(e => e.Entity.RecurringEventId is null).ToList();
        // A series split off one that is changed in the same save has to be created after the old one is cut short.
        var split = series.FirstOrDefault(e => e.State == EntityState.Modified && e.Entity.RecurrenceRule is not null)
            ?.Entity.ExternalEventId;

        foreach (var entry in series)
        {
            var row = entry.Entity;
            switch (entry.State)
            {
                case EntityState.Added:
                    row.Identify(NewId());
                    Queue(SyncOperationKind.Create, row, SyncFields.All, split);
                    break;

                case EntityState.Modified when Changed(entry) is var fields && fields != SyncFields.None:
                    Queue(SyncOperationKind.Update, row, fields, after: null);
                    break;

                case EntityState.Deleted:
                    var own = waiting
                        .Where(o => o.ExternalEventId == row.ExternalEventId || o.AfterExternalEventId == row.ExternalEventId)
                        .ToList();
                    // An event that Google was never asked to create needs no request to delete it.
                    var unsent = own.Any(o => o.Kind == SyncOperationKind.Create && o.ExternalEventId == row.ExternalEventId
                        && o.Attempts == 0);
                    own.ForEach(o => o.Cancel(now));
                    if (!unsent)
                    {
                        Queue(SyncOperationKind.Delete, row, SyncFields.None, after: null);
                    }

                    break;
            }
        }

        foreach (var entry in entries.Where(e => e.Entity.RecurringEventId is not null))
        {
            var row = entry.Entity;
            if (entry.State == EntityState.Deleted)
            {
                waiting.Where(o => o.ExternalEventId == row.ExternalEventId).ToList().ForEach(o => o.Cancel(now));
                // A changed occurrence past the new end of its series can outlive the series' own change at Google,
                // so it is removed there by name. Any other is left to the change to its series.
                var cut = db.ChangeTracker.Entries<CalendarEvent>()
                    .SingleOrDefault(e => e.Entity.Id == row.RecurringEventId && e.State == EntityState.Modified)?.Entity;
                if (cut?.RecurrenceRule is { } rule && row is { Status: EventStatus.Confirmed, ExternalEtag: not null }
                    && ProviderSeries.Until(
                        rule, TimeZones.TryFind(cut.TimeZoneId, out var zone) ? zone : null) is { } end
                    && DateOnly.FromDateTime(row.OriginalStartLocal!.Value) > end.Day)
                {
                    Queue(SyncOperationKind.Delete, row, SyncFields.None, cut.ExternalEventId);
                }

                continue;
            }

            var master = db.ChangeTracker.Entries<CalendarEvent>().Single(e => e.Entity.Id == row.RecurringEventId).Entity;
            var moved = entry.State == EntityState.Modified && entry.Property(e => e.RecurringEventId).IsModified;
            if (entry.State == EntityState.Added || moved)
            {
                // A name of the form Google uses, until Google says which it gave.
                row.Identify(InstanceId(master, row.OriginalStartLocal!.Value));
            }

            if (row.Status == EventStatus.Cancelled)
            {
                if (entry.State == EntityState.Added || moved || entry.Property(e => e.Status).IsModified)
                {
                    Queue(SyncOperationKind.InstanceDelete, row, SyncFields.None, master.ExternalEventId);
                }

                continue;
            }

            var fields = entry.State == EntityState.Added || moved ? Differs(row, master) : Changed(entry);
            if (fields != SyncFields.None)
            {
                Queue(SyncOperationKind.InstanceUpdate, row, fields, master.ExternalEventId);
            }
        }
    }

    /// <summary>A new identifier in the form Google accepts from a client: base32hex, in lower case.</summary>
    public static string NewId()
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuv";
        var bytes = Guid.NewGuid().ToByteArray();
        Span<char> id = stackalloc char[26];
        var (buffer, bits, next) = (0, 0, 0);
        foreach (var value in bytes)
        {
            buffer = ((buffer << 8) | value) & 0xFFFF;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                id[next++] = alphabet[(buffer >> bits) & 31];
            }
        }

        id[next] = alphabet[(buffer << (5 - bits)) & 31];
        return new string(id);
    }

    private static string InstanceId(CalendarEvent master, DateTime originalStart)
    {
        var suffix = master.IsAllDay || !TimeZones.TryFind(master.TimeZoneId, out var zone)
            ? originalStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : ZonedTime.Resolve(originalStart, zone).Utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return $"{master.ExternalEventId}_{suffix}";
    }

    private static SyncFields Changed(EntityEntry<CalendarEvent> entry)
    {
        var fields = SyncFields.None;
        if (entry.Property(e => e.Title).IsModified)
        {
            fields |= SyncFields.Title;
        }

        if (entry.Property(e => e.Description).IsModified)
        {
            fields |= SyncFields.Description;
        }

        if (entry.Property(e => e.Location).IsModified)
        {
            fields |= SyncFields.Location;
        }

        if (ScheduleProperties.Any(name => entry.Property(name).IsModified))
        {
            fields |= SyncFields.Schedule;
        }

        if (entry.Property(e => e.RecurrenceRule).IsModified)
        {
            fields |= SyncFields.Recurrence;
        }

        return fields;
    }

    // What an occurrence's own row says that its series does not.
    private static SyncFields Differs(CalendarEvent row, CalendarEvent master)
    {
        var fields = SyncFields.None;
        if (row.Title != master.Title)
        {
            fields |= SyncFields.Title;
        }

        if (row.Description != master.Description)
        {
            fields |= SyncFields.Description;
        }

        if (row.Location != master.Location)
        {
            fields |= SyncFields.Location;
        }

        if (row.Schedule != master.Schedule.On(DateOnly.FromDateTime(row.OriginalStartLocal!.Value)))
        {
            fields |= SyncFields.Schedule;
        }

        return fields;
    }
}
