using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Projects;

/// <summary>The mapping of <see cref="Project"/>. The ownership conventions are applied afterwards by the context.</summary>
internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("Projects", table =>
        {
            table.HasCheckConstraint("CK_Projects_Name_NotBlank", "char_length(btrim(\"Name\")) > 0");
            table.HasCheckConstraint(
                "CK_Projects_TargetDate",
                "\"TargetDate\" IS NULL OR \"TargetDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");
            table.HasCheckConstraint("CK_Projects_Status", "\"Status\" IN ('Active', 'Archived')");
            table.HasCheckConstraint("CK_Projects_ArchivedUtc_Status", "(\"Status\" = 'Archived') = (\"ArchivedUtc\" IS NOT NULL)");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Name).HasMaxLength(Project.NameMaxLength).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(Project.DescriptionMaxLength);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.KeyPrefix).HasMaxLength(TaskKeySpace.PrefixMaxLength).IsRequired();
        builder.HasOne<TaskKeySpace>().WithMany()
            .HasForeignKey(p => new { p.OwnerId, p.KeyPrefix })
            .HasPrincipalKey(s => new { s.OwnerId, s.Prefix })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(p => new { p.OwnerId, p.KeyPrefix }).IsUnique();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The target of the tasks' composite foreign key, so that a task can only name a project of its own owner.
        builder.HasAlternateKey(p => new { p.OwnerId, p.Id }).HasName("AK_Projects_OwnerId_Id");
        builder.HasIndex(p => new { p.OwnerId, p.Status, p.Name });
        // The calendar reads the projects whose target date is in a range of dates.
        builder.HasIndex(p => new { p.OwnerId, p.TargetDate }).HasFilter("\"TargetDate\" IS NOT NULL");
    }
}
