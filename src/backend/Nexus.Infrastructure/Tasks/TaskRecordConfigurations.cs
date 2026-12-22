using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

internal sealed class TaskKeySpaceConfiguration : IEntityTypeConfiguration<TaskKeySpace>
{
    public void Configure(EntityTypeBuilder<TaskKeySpace> builder)
    {
        builder.ToTable("TaskKeySpaces", table =>
        {
            table.HasCheckConstraint("CK_TaskKeySpaces_Prefix", "\"Prefix\" ~ '^[A-Z][A-Z0-9]{1,9}$'");
            table.HasCheckConstraint("CK_TaskKeySpaces_LastNumber", "\"LastNumber\" >= 0");
        });

        builder.HasKey(s => new { s.OwnerId, s.Prefix });
        builder.Property(s => s.Prefix).HasMaxLength(TaskKeySpace.PrefixMaxLength);
    }
}

/// <summary>A comment belongs to its task: the database removes it when the task is deleted.</summary>
internal sealed class TaskCommentConfiguration : IEntityTypeConfiguration<TaskComment>
{
    public void Configure(EntityTypeBuilder<TaskComment> builder)
    {
        builder.ToTable("TaskComments", table =>
            table.HasCheckConstraint("CK_TaskComments_Text_NotBlank", "char_length(btrim(\"Text\")) > 0"));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Text).HasMaxLength(TaskComment.TextMaxLength).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();
        builder.HasOne<TaskItem>().WithMany()
            .HasForeignKey(c => new { c.OwnerId, c.TaskId })
            .HasPrincipalKey(t => new { t.OwnerId, t.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.OwnerId, c.TaskId, c.CreatedUtc });
    }
}

/// <summary>The history belongs to its task: the database removes it when the task is deleted.</summary>
internal sealed class TaskHistoryConfiguration : IEntityTypeConfiguration<TaskHistoryEntry>
{
    public void Configure(EntityTypeBuilder<TaskHistoryEntry> builder)
    {
        builder.ToTable("TaskHistory");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(h => h.Field).HasConversion<string>().HasMaxLength(16);
        builder.Property(h => h.Move).HasConversion<string>().HasMaxLength(16);
        builder.Property(h => h.Reason).HasMaxLength(TaskItem.ReasonMaxLength);
        builder.Property(h => h.CreatedProjectName).HasMaxLength(Project.NameMaxLength);
        builder.HasOne<TaskItem>().WithMany()
            .HasForeignKey(h => new { h.OwnerId, h.TaskId })
            .HasPrincipalKey(t => new { t.OwnerId, t.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(h => new { h.OwnerId, h.TaskId, h.OccurredUtc });
    }
}
