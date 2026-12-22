using System.Text.Json;
using Nexus.Api.Common;
using Nexus.Api.Security;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;

namespace Nexus.Api.Notes;

public static class NoteEndpoints
{
    private const string Category = "Nexus.Api.Notes";

    /// <summary>The largest body of a save: the document at its limit, with the title and the project state.</summary>
    private const long SaveBodyLimit = NoteContentDocument.MaxBytes + 16 * 1024;

    /// <summary>
    /// Maps <c>/notes</c> and <c>/note-folders</c>. Every endpoint needs authentication, and none takes a user
    /// identifier.
    /// </summary>
    public static RouteGroupBuilder MapNoteEndpoints(this RouteGroupBuilder api)
    {
        var folders = api.MapGroup("/note-folders")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        folders.MapPost("", CreateFolderAsync)
            .WithName("CreateNoteFolder")
            .WithSummary("Creates a folder.")
            .Produces<NoteFolderResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        folders.MapPut("{id:guid}", UpdateFolderAsync)
            .WithName("UpdateNoteFolder")
            .WithSummary("Replaces a folder's name and project association. Needs the current version.")
            .Produces<NoteFolderResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        folders.MapPost("{id:guid}/move", MoveFolderAsync)
            .WithName("MoveNoteFolder")
            .WithSummary("Moves a folder to another parent or position.")
            .Produces<MovedItemResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        folders.MapGet("{id:guid}/deletion-summary", DeletionSummaryAsync)
            .WithName("GetNoteFolderDeletionSummary")
            .WithSummary("What deleting a folder would delete.")
            .Produces<FolderDeletionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        folders.MapDelete("{id:guid}", DeleteFolderAsync)
            .WithName("DeleteNoteFolder")
            .WithSummary("Deletes a folder with every folder, note and attachment inside it.")
            .Produces<FolderDeletionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var notes = api.MapGroup("/notes")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        notes.MapGet("tree", TreeAsync)
            .WithName("GetNoteTree")
            .WithSummary("Every folder and note of the current user, without content.")
            .Produces<NoteTreeResponse>();

        notes.MapGet("search", SearchAsync)
            .WithName("SearchNotes")
            .WithSummary("Notes whose title or text holds the search text.")
            .Produces<PagedResponse<NoteSearchHitResponse>>()
            .ProducesValidationProblem();

        notes.MapPost("", CreateNoteAsync)
            .WithName("CreateNote")
            .WithSummary("Creates an empty note.")
            .Produces<NoteResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        notes.MapGet("{id:guid}", GetNoteAsync)
            .WithName("GetNote")
            .WithSummary("One note with its content and attachments.")
            .Produces<NoteResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        notes.MapPut("{id:guid}", SaveNoteAsync)
            .WithName("SaveNote")
            .WithSummary("Replaces a note's title, content and project association. Needs the current version.")
            .WithMetadata(new RequestBodyLimit(SaveBodyLimit))
            .Produces<SavedNoteResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        notes.MapPost("{id:guid}/move", MoveNoteAsync)
            .WithName("MoveNote")
            .WithSummary("Moves a note to another folder or position.")
            .Produces<MovedItemResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        notes.MapDelete("{id:guid}", DeleteNoteAsync)
            .WithName("DeleteNote")
            .WithSummary("Deletes a note and its attachments.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        notes.MapAttachmentEndpoints();

        return api;
    }

    private static async Task<IResult> TreeAsync(INoteService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(NoteTreeResponse.From(await service.GetTreeAsync(cancellationToken)));

    private static async Task<IResult> SearchAsync(
        string? q, string? page, string? pageSize, INoteService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var request = QueryParsing.Page(errors, page, pageSize);
        if (errors.HasErrors)
        {
            request.Validate(errors);
            TextRules.CheckSearch(errors, q);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.SearchAsync(q, request, cancellationToken);
        return result.ToHttp(found => PagedResponse<NoteSearchHitResponse>.From(found, NoteSearchHitResponse.From));
    }

    private static async Task<IResult> CreateFolderAsync(
        CreateNoteFolderRequest request, INoteFolderService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var association = Association(errors, request.ProjectAssociation);
        if (errors.HasErrors)
        {
            NoteRules.ValidateFolderName(errors, request.Name);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateAsync(
            new CreateNoteFolderCommand(request.Name, request.ParentFolderId, association), cancellationToken);
        if (result is ServiceResult<NoteFolderModel>.Ok ok)
        {
            Logger(loggerFactory).LogInformation("Note folder {FolderId} created.", ok.Value.Id);
        }

        return result.ToCreated(NoteFolderResponse.From, folder => $"{ApiRoutes.V1}/note-folders/{folder.Id}");
    }

    private static async Task<IResult> UpdateFolderAsync(
        Guid id,
        UpdateNoteFolderRequest request,
        INoteFolderService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var association = Association(errors, request.ProjectAssociation);
        if (errors.HasErrors)
        {
            NoteRules.ValidateFolderName(errors, request.Name);
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.UpdateAsync(
            id, new UpdateNoteFolderCommand(request.Name, association, request.Version), cancellationToken);
        if (result is ServiceResult<NoteFolderModel>.Ok)
        {
            Logger(loggerFactory).LogInformation("Note folder {FolderId} updated.", id);
        }

        return result.ToHttp(NoteFolderResponse.From);
    }

    private static async Task<IResult> MoveFolderAsync(
        Guid id,
        MoveNoteFolderRequest request,
        INoteFolderService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var result = await service.MoveAsync(id, new MoveItemCommand(request.ParentFolderId, request.Position), cancellationToken);
        if (result is ServiceResult<MovedItemModel>.Ok)
        {
            Logger(loggerFactory).LogInformation("Note folder {FolderId} moved.", id);
        }

        return result.ToHttp(MovedItemResponse.From);
    }

    private static async Task<IResult> DeletionSummaryAsync(
        Guid id, INoteFolderService service, CancellationToken cancellationToken) =>
        (await service.DeletionSummaryAsync(id, cancellationToken)).ToHttp(FolderDeletionResponse.From);

    private static async Task<IResult> DeleteFolderAsync(
        Guid id, INoteFolderService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        if (result is ServiceResult<FolderDeletionModel>.Ok ok)
        {
            Logger(loggerFactory).LogInformation(
                "Note folder {FolderId} deleted with {FolderCount} folders, {NoteCount} notes and {AttachmentCount} attachments.",
                id, ok.Value.FolderCount, ok.Value.NoteCount, ok.Value.AttachmentCount);
        }

        return result.ToHttp(FolderDeletionResponse.From);
    }

    private static async Task<IResult> CreateNoteAsync(
        CreateNoteRequest request, INoteService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var association = Association(errors, request.ProjectAssociation);
        if (errors.HasErrors)
        {
            NoteRules.ValidateTitle(errors, request.Title);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateAsync(
            new CreateNoteCommand(request.Title, request.FolderId, association), cancellationToken);
        if (result is ServiceResult<NoteModel>.Ok ok)
        {
            Logger(loggerFactory).LogInformation("Note {NoteId} created.", ok.Value.Id);
        }

        return result.ToCreated(NoteResponse.From, note => $"{ApiRoutes.V1}/notes/{note.Id}");
    }

    private static async Task<IResult> GetNoteAsync(Guid id, INoteService service, CancellationToken cancellationToken) =>
        (await service.GetAsync(id, cancellationToken)).ToHttp(NoteResponse.From);

    private static async Task<IResult> SaveNoteAsync(
        Guid id,
        UpdateNoteRequest request,
        INoteService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var association = Association(errors, request.ProjectAssociation);
        if (errors.HasErrors)
        {
            NoteRules.ValidateTitle(errors, request.Title);
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var content = request.Content is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } document
            ? document.GetRawText()
            : null;
        var result = await service.SaveAsync(
            id, new SaveNoteCommand(request.Title, content, association, request.Version), cancellationToken);
        if (result is ServiceResult<SavedNoteModel>.Ok)
        {
            Logger(loggerFactory).LogInformation("Note {NoteId} saved.", id);
        }

        return result.ToHttp(SavedNoteResponse.From);
    }

    private static async Task<IResult> MoveNoteAsync(
        Guid id,
        MoveNoteRequest request,
        INoteService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var result = await service.MoveAsync(id, new MoveItemCommand(request.FolderId, request.Position), cancellationToken);
        if (result is ServiceResult<MovedItemModel>.Ok)
        {
            Logger(loggerFactory).LogInformation("Note {NoteId} moved.", id);
        }

        return result.ToHttp(MovedItemResponse.From);
    }

    private static async Task<IResult> DeleteNoteAsync(
        Guid id, INoteService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        if (result is ServiceResult.Ok)
        {
            Logger(loggerFactory).LogInformation("Note {NoteId} deleted.", id);
        }

        return result.ToNoContent();
    }

    // Identifiers, outcomes and sizes only. Names, titles, content, file names and search text are never logged.
    internal static ILogger Logger(ILoggerFactory loggerFactory) => loggerFactory.CreateLogger(Category);

    private static ProjectAssociationInput Association(ValidationErrors errors, ProjectAssociationRequest? request) =>
        request is null
            ? ProjectAssociationInput.Inherit
            : new ProjectAssociationInput(
                QueryParsing.Enum(
                    errors, "projectAssociation.mode", "project association", request.Mode ?? string.Empty,
                    ProjectAssociationMode.Inherit),
                request.ProjectId);
}
