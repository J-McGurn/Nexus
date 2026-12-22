using Nexus.Domain.Notes;

namespace Nexus.Application.Notes;

/// <summary>The project state that a command asks for. A project is named exactly when the mode is Project.</summary>
public sealed record ProjectAssociationInput(ProjectAssociationMode Mode, Guid? ProjectId)
{
    public static readonly ProjectAssociationInput Inherit = new(ProjectAssociationMode.Inherit, null);
}

/// <summary>The project that applies to an item, and where it comes from.</summary>
public sealed record EffectiveProjectModel(
    Guid? ProjectId,
    string? ProjectName,
    EffectiveProjectSource Source,
    Guid? SourceFolderId,
    string? SourceFolderName);

/// <summary>What an item states about its project, and what follows from it.</summary>
public sealed record ProjectAssociationModel(
    ProjectAssociationMode Mode,
    Guid? ProjectId,
    string? ProjectName,
    bool ProjectArchived,
    EffectiveProjectModel Effective);

public sealed record NoteFolderModel(
    Guid Id,
    Guid? ParentFolderId,
    string Name,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationModel ProjectAssociation);

/// <summary>A note as the tree shows it, without its content.</summary>
public sealed record NoteSummaryModel(
    Guid Id,
    Guid? FolderId,
    string Title,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationModel ProjectAssociation);

public sealed record NoteTreeModel(IReadOnlyList<NoteFolderModel> Folders, IReadOnlyList<NoteSummaryModel> Notes);

/// <param name="Referenced">Whether the saved document shows or names the file.</param>
public sealed record NoteAttachmentModel(
    Guid Id,
    string FileName,
    NoteAttachmentKind Kind,
    string ContentType,
    long SizeBytes,
    DateTimeOffset CreatedUtc,
    bool Referenced);

/// <param name="Content">The document as JSON.</param>
public sealed record NoteModel(
    Guid Id,
    Guid? FolderId,
    string Title,
    string Content,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationModel ProjectAssociation,
    IReadOnlyList<NoteAttachmentModel> Attachments);

/// <param name="Title">The title as stored, without surrounding white space.</param>
public sealed record SavedNoteModel(
    string Title,
    string Version,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationModel ProjectAssociation);

/// <param name="EffectiveChangedCount">
/// How many of the moved item and the items inside it now have a different effective project.
/// </param>
public sealed record MovedItemModel(Guid Id, int EffectiveChangedCount);

/// <param name="FolderCount">The folders inside the folder, not counting itself.</param>
public sealed record FolderDeletionModel(int FolderCount, int NoteCount, int AttachmentCount, long AttachmentBytes);

public sealed record FolderPathModel(Guid Id, string Name);

/// <param name="FolderPath">The folders from the root down to the one that holds the note.</param>
/// <param name="Snippet">Plain text around the first match, or the start of the note when only the title matches.</param>
public sealed record NoteSearchHitModel(
    Guid Id,
    string Title,
    IReadOnlyList<FolderPathModel> FolderPath,
    string Snippet,
    DateTimeOffset UpdatedUtc);

/// <summary>A file to be sent to its owner.</summary>
public sealed record NoteAttachmentFile(string FileName, NoteAttachmentKind Kind, string ContentType, byte[] Data);

public sealed record CreateNoteFolderCommand(
    string? Name, Guid? ParentFolderId, ProjectAssociationInput ProjectAssociation);

public sealed record UpdateNoteFolderCommand(
    string? Name, ProjectAssociationInput ProjectAssociation, string? Version);

/// <param name="Position">The place among the new siblings, not counting the item itself. Null means the end.</param>
public sealed record MoveItemCommand(Guid? ParentFolderId, int? Position);

public sealed record CreateNoteCommand(string? Title, Guid? FolderId, ProjectAssociationInput ProjectAssociation);

/// <param name="Content">The document as JSON. Null means that none was sent, which is refused.</param>
public sealed record SaveNoteCommand(
    string? Title, string? Content, ProjectAssociationInput ProjectAssociation, string? Version);
