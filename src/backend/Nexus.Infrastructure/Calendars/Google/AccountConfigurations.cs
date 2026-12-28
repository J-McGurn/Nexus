using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>The mappings of the connected account and what goes with it.</summary>
internal sealed class CalendarAccountConfiguration : IEntityTypeConfiguration<CalendarAccount>
{
    public void Configure(EntityTypeBuilder<CalendarAccount> builder)
    {
        builder.ToTable("CalendarAccounts", table =>
        {
            table.HasCheckConstraint("CK_CalendarAccounts_Provider", "\"Provider\" IN ('Google')");
            table.HasCheckConstraint("CK_CalendarAccounts_Status", "\"Status\" IN ('Connected', 'NeedsReconnection')");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Provider).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(a => a.AccountLabel).HasMaxLength(CalendarAccount.LabelMaxLength).IsRequired();
        builder.Property(a => a.TokenKeyId).HasMaxLength(TokenKeyOptions.KeyIdMaxLength).IsRequired();
        builder.Property(a => a.LastErrorCode).HasMaxLength(CalendarAccount.ErrorCodeMaxLength);
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The target of the calendars' composite foreign key.
        builder.HasAlternateKey(a => new { a.OwnerId, a.Id }).HasName("AK_CalendarAccounts_OwnerId_Id");

        // One account of a provider for each user.
        builder.HasIndex(a => new { a.OwnerId, a.Provider }).IsUnique();

        // What the background sync asks for.
        builder.HasIndex(a => new { a.Status, a.NextSyncUtc });
    }
}

internal sealed class CalendarAuthorisationConfiguration : IEntityTypeConfiguration<CalendarAuthorisation>
{
    public void Configure(EntityTypeBuilder<CalendarAuthorisation> builder)
    {
        builder.ToTable("CalendarAuthorisations");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.TokenKeyId).HasMaxLength(TokenKeyOptions.KeyIdMaxLength).IsRequired();
        builder.HasIndex(a => a.StateHash).IsUnique();
    }
}

internal sealed class ExternalCalendarSyncStateConfiguration : IEntityTypeConfiguration<ExternalCalendarSyncState>
{
    public void Configure(EntityTypeBuilder<ExternalCalendarSyncState> builder)
    {
        builder.ToTable("ExternalCalendarSyncStates", table => table.HasCheckConstraint(
            "CK_ExternalCalendarSyncStates_Status", "\"Status\" IN ('Ok', 'Retrying', 'Failed', 'Unavailable')"));

        builder.HasKey(s => s.CalendarId);
        builder.Property(s => s.CalendarId).ValueGeneratedNever();
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(s => s.LastErrorCode).HasMaxLength(CalendarAccount.ErrorCodeMaxLength);
        builder.Property(s => s.ChannelId).HasMaxLength(64);
        builder.Property(s => s.ChannelResourceId).HasMaxLength(256);
        // How a notification is matched to its calendar.
        builder.HasIndex(s => s.ChannelId).IsUnique();

        // The owner is part of the key that names the calendar, and removing a calendar removes its state.
        builder.HasOne<NexusCalendar>().WithOne()
            .HasForeignKey<ExternalCalendarSyncState>(s => new { s.OwnerId, s.CalendarId })
            .HasPrincipalKey<NexusCalendar>(c => new { c.OwnerId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CalendarSyncOperationConfiguration : IEntityTypeConfiguration<CalendarSyncOperation>
{
    public void Configure(EntityTypeBuilder<CalendarSyncOperation> builder)
    {
        builder.ToTable("CalendarSyncOperations", table =>
        {
            table.HasCheckConstraint(
                "CK_CalendarSyncOperations_Kind",
                "\"Kind\" IN ('Create', 'Update', 'Delete', 'InstanceUpdate', 'InstanceDelete')");
            table.HasCheckConstraint(
                "CK_CalendarSyncOperations_State", "\"State\" IN ('Pending', 'Done', 'Failed', 'Cancelled')");
        });

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(o => o.State).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(o => o.ExternalEventId).HasMaxLength(CalendarEvent.ExternalIdMaxLength).IsRequired();
        builder.Property(o => o.AfterExternalEventId).HasMaxLength(CalendarEvent.ExternalIdMaxLength);
        builder.Property(o => o.OriginalStartLocal).HasColumnType("timestamp without time zone");
        builder.Property(o => o.Etag).HasMaxLength(256);
        builder.Property(o => o.EventTitle).HasMaxLength(CalendarEvent.TitleMaxLength).IsRequired();
        builder.Property(o => o.LastErrorCode).HasMaxLength(CalendarSyncOperation.ErrorCodeMaxLength);
        // A change that is being sent cannot be cancelled from under the sender.
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // Both keys carry the owner, and removing the account or the calendar removes what was still to be sent.
        builder.HasOne<CalendarAccount>().WithMany()
            .HasForeignKey(o => new { o.OwnerId, o.AccountId })
            .HasPrincipalKey(a => new { a.OwnerId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<NexusCalendar>().WithMany()
            .HasForeignKey(o => new { o.OwnerId, o.CalendarId })
            .HasPrincipalKey(c => new { c.OwnerId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(o => new { o.OwnerId, o.AccountId, o.State, o.RequestedUtc });
        builder.HasIndex(o => new { o.OwnerId, o.ExternalEventId });
    }
}

internal sealed class CalendarSyncNoticeConfiguration : IEntityTypeConfiguration<CalendarSyncNotice>
{
    public void Configure(EntityTypeBuilder<CalendarSyncNotice> builder)
    {
        builder.ToTable("CalendarSyncNotices");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(n => n.Subject).HasMaxLength(CalendarEvent.TitleMaxLength);
        builder.HasIndex(n => new { n.OwnerId, n.CreatedUtc });
    }
}
