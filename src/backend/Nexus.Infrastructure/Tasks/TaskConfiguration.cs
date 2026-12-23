using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

/// <summary>The mapping of <see cref="TaskItem"/>. The ownership conventions are applied afterwards by the context.</summary>
internal sealed class TaskConfiguration : IEntityTypeConfiguration<TaskItem>
{
    public void Configure(EntityTypeBuilder<TaskItem> builder)
    {
        // Status numbers: 0 to do, 1 in progress, 2 blocked, 3 done, 4 cancelled.
        builder.ToTable("Tasks", table =>
        {
            table.HasCheckConstraint("CK_Tasks_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
            table.HasCheckConstraint("CK_Tasks_Status", "\"Status\" BETWEEN 0 AND 4");
            table.HasCheckConstraint("CK_Tasks_CompletedUtc_Status", "(\"Status\" = 3) = (\"CompletedUtc\" IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_Tasks_StatusBeforeBlock",
                "(\"Status\" = 2) = (\"StatusBeforeBlock\" IS NOT NULL) AND (\"StatusBeforeBlock\" IS NULL OR \"StatusBeforeBlock\" IN (0, 1))");
            table.HasCheckConstraint(
                "CK_Tasks_StatusReason",
                "(\"Status\" IN (2, 4)) = (\"StatusReason\" IS NOT NULL) AND (\"StatusReason\" IS NULL OR char_length(btrim(\"StatusReason\")) > 0)");
            table.HasCheckConstraint("CK_Tasks_Priority", "\"Priority\" BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_Tasks_KeyNumber", "\"KeyNumber\" >= 1");
            table.HasCheckConstraint(
                "CK_Tasks_DueDate_Range",
                "\"DueDate\" IS NULL OR \"DueDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");
            table.HasCheckConstraint(
                "CK_Tasks_StartDate",
                "\"StartDate\" IS NULL OR (\"StartDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31' AND (\"DueDate\" IS NULL OR \"StartDate\" <= \"DueDate\"))");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Title).HasMaxLength(TaskItem.TitleMaxLength).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(TaskItem.DescriptionMaxLength);
        builder.Property(t => t.KeyPrefix).HasMaxLength(TaskKeySpace.PrefixMaxLength).IsRequired();
        builder.Ignore(t => t.Key);

        // Numbers, not names, so that sorting by status follows the workflow and by priority follows importance.
        builder.Property(t => t.Status).HasConversion<short>().IsRequired();
        builder.Property(t => t.StatusBeforeBlock).HasConversion<short?>();
        builder.Property(t => t.StatusReason).HasMaxLength(TaskItem.ReasonMaxLength);
        builder.Property(t => t.Priority).HasConversion<short>().HasDefaultValue(TaskPriorities.Default).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The owner is part of the key that names the project, so the database refuses a link to another user's
        // project whatever the application does. A null project is not checked. Restrict, so that deleting a project
        // has to unlink its tasks first and can never delete them.
        builder.HasOne<Project>().WithMany()
            .HasForeignKey(t => new { t.OwnerId, t.ProjectId })
            .HasPrincipalKey(p => new { p.OwnerId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // Numbers are issued by the key space, and no two tasks of one owner share a key.
        builder.HasOne<TaskKeySpace>().WithMany()
            .HasForeignKey(t => new { t.OwnerId, t.KeyPrefix })
            .HasPrincipalKey(s => new { s.OwnerId, s.Prefix })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(t => new { t.OwnerId, t.KeyPrefix, t.KeyNumber }).IsUnique();

        // The target of the history and comment keys, so that neither can belong to another owner's task.
        builder.HasAlternateKey(t => new { t.OwnerId, t.Id }).HasName("AK_Tasks_OwnerId_Id");

        builder.HasIndex(t => new { t.OwnerId, t.ProjectId, t.Status });
        builder.HasIndex(t => new { t.OwnerId, t.Status, t.CreatedUtc });
        builder.HasIndex(t => new { t.OwnerId, t.Status, t.DueDate });
        // The calendar reads the tasks due in a range of dates, whatever their status.
        builder.HasIndex(t => new { t.OwnerId, t.DueDate }).HasFilter("\"DueDate\" IS NOT NULL");
    }
}
