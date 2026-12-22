using System.Text.Json;
using Nexus.Api.Common;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;

namespace Nexus.Api.Notes;

/// <summary>
/// The request bodies carry the editable fields only. They name other records (a parent folder, a project) only
/// through the properties on the allow-list that a test enforces, and each is checked to be the caller's.
/// </summary>
public sealed record ProjectAssociationRequest(string? Mode, Guid? ProjectId);

public sealed record CreateNoteFolderRequest(
    string? Name, Guid? ParentFolderId, ProjectAssociationRequest? ProjectAssociation);

public sealed record UpdateNoteFolderRequest(
    string? Name, ProjectAssociationRequest? ProjectAssociation, string? Version);

public sealed record MoveNoteFolderRequest(Guid? ParentFolderId, int? Position);

public sealed record CreateNoteRequest(string? Title, Guid? FolderId, ProjectAssociationRequest? ProjectAssociation);

public sealed record UpdateNoteRequest(
    string? Title, JsonElement? Content, ProjectAssociationRequest? ProjectAssociation, string? Version);

public sealed record MoveNoteRequest(Guid? FolderId, int? Position);

public sealed record EffectiveProjectResponse(
    Guid? ProjectId, string? ProjectName, string Source, Guid? SourceFolderId, string? SourceFolderName);

public sealed record ProjectAssociationResponse(
    string Mode, Guid? ProjectId, string? ProjectName, bool ProjectArchived, EffectiveProjectResponse Effective)
{
    public static ProjectAssociationResponse From(ProjectAssociationModel model) =>
        new(
            EnumNames<ProjectAssociationMode>.Name(model.Mode),
            model.ProjectId,
            model.ProjectName,
            model.ProjectArchived,
            new EffectiveProjectResponse(
                model.Effective.ProjectId,
                model.Effective.ProjectName,
                EnumNames<EffectiveProjectSource>.Name(model.Effective.Source),
                model.Effective.SourceFolderId,
                model.Effective.SourceFolderName));
}

public sealed record NoteFolderResponse(
    Guid Id,
    Guid? ParentFolderId,
    string Name,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationResponse ProjectAssociation)
{
    public static NoteFolderResponse From(NoteFolderModel model) =>
        new(
            model.Id, model.ParentFolderId, model.Name, model.Position, model.Version, model.CreatedUtc, model.UpdatedUtc,
            ProjectAssociationResponse.From(model.ProjectAssociation));
}

public sealed record NoteSummaryResponse(
    Guid Id,
    Guid? FolderId,
    string Title,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationResponse ProjectAssociation)
{
    public static NoteSummaryResponse From(NoteSummaryModel model) =>
        new(
            model.Id, model.FolderId, model.Title, model.Position, model.Version, model.CreatedUtc, model.UpdatedUtc,
            ProjectAssociationResponse.From(model.ProjectAssociation));
}

public sealed record NoteTreeResponse(
    IReadOnlyList<NoteFolderResponse> Folders, IReadOnlyList<NoteSummaryResponse> Notes)
{
    public static NoteTreeResponse From(NoteTreeModel model) =>
        new([.. model.Folders.Select(NoteFolderResponse.From)], [.. model.Notes.Select(NoteSummaryResponse.From)]);
}

public sealed record NoteAttachmentResponse(
    Guid Id,
    string FileName,
    string Kind,
    string ContentType,
    long SizeBytes,
    DateTimeOffset CreatedUtc,
    bool Referenced)
{
    public static NoteAttachmentResponse From(NoteAttachmentModel model) =>
        new(
            model.Id, model.FileName, EnumNames<NoteAttachmentKind>.Name(model.Kind), model.ContentType, model.SizeBytes,
            model.CreatedUtc, model.Referenced);
}

public sealed record NoteResponse(
    Guid Id,
    Guid? FolderId,
    string Title,
    JsonElement Content,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    ProjectAssociationResponse ProjectAssociation,
    IReadOnlyList<NoteAttachmentResponse> Attachments)
{
    public static NoteResponse From(NoteModel model)
    {
        using var document = JsonDocument.Parse(
            model.Content, new JsonDocumentOptions { MaxDepth = NoteContentDocument.JsonMaxDepth });
        return new NoteResponse(
            model.Id, model.FolderId, model.Title, document.RootElement.Clone(), model.Position, model.Version,
            model.CreatedUtc, model.UpdatedUtc, ProjectAssociationResponse.From(model.ProjectAssociation),
            [.. model.Attachments.Select(NoteAttachmentResponse.From)]);
    }
}

public sealed record SavedNoteResponse(
    string Title, string Version, DateTimeOffset UpdatedUtc, ProjectAssociationResponse ProjectAssociation)
{
    public static SavedNoteResponse From(SavedNoteModel model) =>
        new(model.Title, model.Version, model.UpdatedUtc, ProjectAssociationResponse.From(model.ProjectAssociation));
}

public sealed record MovedItemResponse(Guid Id, int EffectiveChangedCount)
{
    public static MovedItemResponse From(MovedItemModel model) => new(model.Id, model.EffectiveChangedCount);
}

public sealed record FolderDeletionResponse(int FolderCount, int NoteCount, int AttachmentCount, long AttachmentBytes)
{
    public static FolderDeletionResponse From(FolderDeletionModel model) =>
        new(model.FolderCount, model.NoteCount, model.AttachmentCount, model.AttachmentBytes);
}

public sealed record FolderPathResponse(Guid Id, string Name);

public sealed record NoteSearchHitResponse(
    Guid Id, string Title, IReadOnlyList<FolderPathResponse> FolderPath, string Snippet, DateTimeOffset UpdatedUtc)
{
    public static NoteSearchHitResponse From(NoteSearchHitModel model) =>
        new(
            model.Id, model.Title, [.. model.FolderPath.Select(f => new FolderPathResponse(f.Id, f.Name))],
            model.Snippet, model.UpdatedUtc);
}
