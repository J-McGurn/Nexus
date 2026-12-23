using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars;

/// <summary>The mapping of <see cref="NexusCalendar"/>. The ownership conventions are applied afterwards by the context.</summary>
internal sealed class CalendarConfiguration : IEntityTypeConfiguration<NexusCalendar>
{
    public void Configure(EntityTypeBuilder<NexusCalendar> builder)
    {
        builder.ToTable("Calendars", table =>
        {
            table.HasCheckConstraint("CK_Calendars_Name_NotBlank", "char_length(btrim(\"Name\")) > 0");
            table.HasCheckConstraint("CK_Calendars_Kind", $"\"Kind\" IN ({Quoted(Enum.GetNames<CalendarKind>())})");
            table.HasCheckConstraint("CK_Calendars_ColourKey", $"\"ColourKey\" IN ({Quoted(CalendarColours.All)})");
        });

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(NexusCalendar.NameMaxLength).IsRequired();
        builder.Property(c => c.ColourKey).HasMaxLength(CalendarColours.KeyMaxLength).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The target of the events' composite foreign key, so that an event can only be in a calendar of its own owner.
        builder.HasAlternateKey(c => new { c.OwnerId, c.Id }).HasName("AK_Calendars_OwnerId_Id");

        // One calendar of each kind for each user, also when two first reads race.
        builder.HasIndex(c => new { c.OwnerId, c.Kind }).IsUnique();
    }

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(value => $"'{value}'"));
}

/// <summary>The mapping of <see cref="CalendarEvent"/>.</summary>
internal sealed class CalendarEventConfiguration : IEntityTypeConfiguration<CalendarEvent>
{
    private const string LocalTime = "timestamp without time zone";

    public void Configure(EntityTypeBuilder<CalendarEvent> builder)
    {
        builder.ToTable("CalendarEvents", table =>
        {
            table.HasCheckConstraint("CK_CalendarEvents_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
            table.HasCheckConstraint("CK_CalendarEvents_Origin", "\"Origin\" IN ('Nexus', 'Google')");

            // An all-day event has dates and nothing else. A timed event has local times, its zone and the instants.
            table.HasCheckConstraint(
                "CK_CalendarEvents_Schedule",
                "(\"IsAllDay\" AND \"StartDate\" IS NOT NULL AND \"EndDate\" IS NOT NULL AND \"EndDate\" > \"StartDate\" "
                + "AND \"StartLocal\" IS NULL AND \"EndLocal\" IS NULL AND \"TimeZoneId\" IS NULL AND \"StartUtc\" IS NULL AND \"EndUtc\" IS NULL) "
                + "OR (NOT \"IsAllDay\" AND \"StartDate\" IS NULL AND \"EndDate\" IS NULL "
                + "AND \"StartLocal\" IS NOT NULL AND \"EndLocal\" IS NOT NULL AND \"TimeZoneId\" IS NOT NULL "
                + "AND \"StartUtc\" IS NOT NULL AND \"EndUtc\" IS NOT NULL AND \"EndUtc\" > \"StartUtc\")");

            table.HasCheckConstraint("CK_CalendarEvents_Status", "\"Status\" IN ('Confirmed', 'Cancelled')");

            // A row is a single event, a series, or one occurrence of a series, and only an occurrence can be cancelled.
            table.HasCheckConstraint(
                "CK_CalendarEvents_Series",
                "(\"RecurringEventId\" IS NULL) = (\"OriginalStartLocal\" IS NULL) "
                + "AND (\"RecurrenceRule\" IS NULL OR \"RecurringEventId\" IS NULL) "
                + "AND (\"RecurrenceUntilUtc\" IS NULL OR \"RecurrenceRule\" IS NOT NULL) "
                + "AND (\"OriginalStartTimeZoneId\" IS NULL OR \"RecurringEventId\" IS NOT NULL) "
                + "AND (\"Status\" = 'Confirmed' OR \"RecurringEventId\" IS NOT NULL)");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Origin).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Title).HasMaxLength(CalendarEvent.TitleMaxLength).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(CalendarEvent.DescriptionMaxLength);
        builder.Property(e => e.Location).HasMaxLength(CalendarEvent.LocationMaxLength);
        builder.Property(e => e.StartLocal).HasColumnType(LocalTime);
        builder.Property(e => e.EndLocal).HasColumnType(LocalTime);
        builder.Property(e => e.TimeZoneId).HasMaxLength(TimeZones.IdentifierMaxLength);
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The owner is part of the key that names the calendar, so the database refuses an event in another user's
        // calendar whatever the application does.
        builder.HasOne<NexusCalendar>().WithMany()
            .HasForeignKey(e => new { e.OwnerId, e.CalendarId })
            .HasPrincipalKey(c => new { c.OwnerId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.OwnerId, e.CalendarId, e.StartUtc, e.EndUtc });
        builder.HasIndex(e => new { e.OwnerId, e.StartDate, e.EndDate });

        builder.Property(e => e.Status)
            .HasConversion<string>().HasMaxLength(16).HasDefaultValue(EventStatus.Confirmed).IsRequired();
        builder.Property(e => e.RecurrenceRule).HasMaxLength(RecurrenceRule.TextMaxLength);
        builder.Property(e => e.OriginalStartLocal).HasColumnType(LocalTime);
        builder.Property(e => e.OriginalStartTimeZoneId).HasMaxLength(TimeZones.IdentifierMaxLength);

        // An occurrence names its series with the owner and the calendar, so the database refuses a row that hangs
        // from another user's series, or from one in another calendar. Removing a series removes its rows.
        builder.HasAlternateKey(e => new { e.OwnerId, e.CalendarId, e.Id })
            .HasName("AK_CalendarEvents_OwnerId_CalendarId_Id");
        builder.HasOne<CalendarEvent>().WithMany()
            .HasForeignKey(e => new { e.OwnerId, e.CalendarId, e.RecurringEventId })
            .HasPrincipalKey(e => new { e.OwnerId, e.CalendarId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // One row for each occurrence. The zone is null for an all-day series, and two nulls count as the same.
        builder.HasIndex(e => new { e.RecurringEventId, e.OriginalStartLocal, e.OriginalStartTimeZoneId })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"RecurringEventId\" IS NOT NULL");
        builder.HasIndex(e => new { e.OwnerId, e.RecurrenceUntilUtc }).HasFilter("\"RecurrenceRule\" IS NOT NULL");
    }
}
