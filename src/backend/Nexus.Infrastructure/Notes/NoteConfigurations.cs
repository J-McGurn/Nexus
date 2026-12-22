using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexus.Domain.Notes;
using Nexus.Domain.Projects;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

// The mappings of the Notes module. The ownership conventions are applied afterwards by the context. Every key that
// names another record includes the owner, so the database refuses a link between the records of two users whatever
// the application does.

internal sealed class NoteFolderConfiguration : IEntityTypeConfiguration<NoteFolder>
{
    public void Configure(EntityTypeBuilder<NoteFolder> builder)
    {
        builder.ToTable("NoteFolders", table =>
        {
            table.HasCheckConstraint("CK_NoteFolders_Name_NotBlank", "char_length(btrim(\"Name\")) > 0");
            table.HasCheckConstraint("CK_NoteFolders_Position", "\"Position\" >= 0");
            table.HasCheckConstraint("CK_NoteFolders_ParentFolderId", "\"ParentFolderId\" <> \"Id\"");
            table.HasCheckConstraint("CK_NoteFolders_ProjectMode", "\"ProjectMode\" IN ('Inherit', 'Project', 'None')");
            table.HasCheckConstraint("CK_NoteFolders_ProjectId", "(\"ProjectMode\" = 'Project') = (\"ProjectId\" IS NOT NULL)");
        });

        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Name).HasMaxLength(NoteFolder.NameMaxLength).IsRequired();
        builder.Property(f => f.ProjectMode).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();
        builder.Ignore(f => f.Association);

        builder.HasAlternateKey(f => new { f.OwnerId, f.Id }).HasName("AK_NoteFolders_OwnerId_Id");

        // Deleting a folder deletes what is inside it, at every depth, in the one statement.
        builder.HasOne<NoteFolder>().WithMany()
            .HasForeignKey(f => new { f.OwnerId, f.ParentFolderId })
            .HasPrincipalKey(f => new { f.OwnerId, f.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict, so that a project cannot be deleted before the Notes module has cleared the references to it.
        builder.HasOne<Project>().WithMany()
            .HasForeignKey(f => new { f.OwnerId, f.ProjectId })
            .HasPrincipalKey(p => new { p.OwnerId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(f => new { f.OwnerId, f.ParentFolderId, f.Position });
    }
}

internal sealed class NoteConfiguration : IEntityTypeConfiguration<Note>
{
    public void Configure(EntityTypeBuilder<Note> builder)
    {
        builder.ToTable("Notes", table =>
        {
            table.HasCheckConstraint("CK_Notes_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
            table.HasCheckConstraint("CK_Notes_Position", "\"Position\" >= 0");
            table.HasCheckConstraint("CK_Notes_ProjectMode", "\"ProjectMode\" IN ('Inherit', 'Project', 'None')");
            table.HasCheckConstraint("CK_Notes_ProjectId", "(\"ProjectMode\" = 'Project') = (\"ProjectId\" IS NOT NULL)");
        });

        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Title).HasMaxLength(Note.TitleMaxLength).IsRequired();
        builder.Property(n => n.Content).HasColumnType("jsonb").IsRequired();
        builder.Property(n => n.PlainText).IsRequired();
        builder.Property(n => n.ProjectMode).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property<uint>(ConcurrencyToken.ColumnName).IsRowVersion();
        builder.Ignore(n => n.Association);

        builder.HasAlternateKey(n => new { n.OwnerId, n.Id }).HasName("AK_Notes_OwnerId_Id");

        builder.HasOne<NoteFolder>().WithMany()
            .HasForeignKey(n => new { n.OwnerId, n.FolderId })
            .HasPrincipalKey(f => new { f.OwnerId, f.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Project>().WithMany()
            .HasForeignKey(n => new { n.OwnerId, n.ProjectId })
            .HasPrincipalKey(p => new { p.OwnerId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(n => new { n.OwnerId, n.FolderId, n.Position });
    }
}

internal sealed class NoteAttachmentConfiguration : IEntityTypeConfiguration<NoteAttachment>
{
    public void Configure(EntityTypeBuilder<NoteAttachment> builder)
    {
        builder.ToTable("NoteAttachments", table =>
        {
            table.HasCheckConstraint("CK_NoteAttachments_Kind", "\"Kind\" IN ('Image', 'File')");
            table.HasCheckConstraint("CK_NoteAttachments_SizeBytes", "\"SizeBytes\" > 0");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.FileName).HasMaxLength(NoteAttachment.FileNameMaxLength).IsRequired();
        builder.Property(a => a.Kind).HasConversion<string>().HasMaxLength(8).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(NoteAttachment.ContentTypeMaxLength).IsRequired();

        builder.HasAlternateKey(a => new { a.OwnerId, a.Id }).HasName("AK_NoteAttachments_OwnerId_Id");

        builder.HasOne<Note>().WithMany()
            .HasForeignKey(a => new { a.OwnerId, a.NoteId })
            .HasPrincipalKey(n => new { n.OwnerId, n.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => new { a.OwnerId, a.NoteId });
    }
}

internal sealed class NoteAttachmentContentConfiguration : IEntityTypeConfiguration<NoteAttachmentContent>
{
    public void Configure(EntityTypeBuilder<NoteAttachmentContent> builder)
    {
        builder.ToTable("NoteAttachmentContents");
        builder.HasKey(c => c.AttachmentId);
        builder.Property(c => c.AttachmentId).ValueGeneratedNever();
        builder.Property(c => c.Data).IsRequired();

        builder.HasOne<NoteAttachment>().WithOne()
            .HasForeignKey<NoteAttachmentContent>(c => new { c.OwnerId, c.AttachmentId })
            .HasPrincipalKey<NoteAttachment>(a => new { a.OwnerId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
