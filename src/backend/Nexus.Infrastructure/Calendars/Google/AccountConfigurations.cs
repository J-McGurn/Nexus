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

        // The owner is part of the key that names the calendar, and removing a calendar removes its state.
        builder.HasOne<NexusCalendar>().WithOne()
            .HasForeignKey<ExternalCalendarSyncState>(s => new { s.OwnerId, s.CalendarId })
            .HasPrincipalKey<NexusCalendar>(c => new { c.OwnerId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
