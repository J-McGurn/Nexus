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
        builder.ToTable("Tasks", table =>
        {
            table.HasCheckConstraint("CK_Tasks_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
            table.HasCheckConstraint("CK_Tasks_Status", "\"Status\" IN ('Open', 'Completed')");
            table.HasCheckConstraint("CK_Tasks_CompletedUtc_Status", "(\"Status\" = 'Completed') = (\"CompletedUtc\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Tasks_Priority", "\"Priority\" BETWEEN 0 AND 3");
            table.HasCheckConstraint(
                "CK_Tasks_DueDate_Range",
                "\"DueDate\" IS NULL OR \"DueDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Title).HasMaxLength(TaskItem.TitleMaxLength).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(TaskItem.DescriptionMaxLength);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        // A number, not a name, so that sorting by priority sorts by importance.
        builder.Property(t => t.Priority).HasConversion<short>().HasDefaultValue(TaskPriority.None).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();

        // The owner is part of the key that names the project, so the database refuses a link to another user's
        // project whatever the application does. A null project is not checked. Restrict, so that deleting a project
        // has to unlink its tasks first and can never delete them.
        builder.HasOne<Project>().WithMany()
            .HasForeignKey(t => new { t.OwnerId, t.ProjectId })
            .HasPrincipalKey(p => new { p.OwnerId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => new { t.OwnerId, t.ProjectId, t.Status });
        builder.HasIndex(t => new { t.OwnerId, t.Status, t.CreatedUtc });
        builder.HasIndex(t => new { t.OwnerId, t.Status, t.DueDate });
    }
}
