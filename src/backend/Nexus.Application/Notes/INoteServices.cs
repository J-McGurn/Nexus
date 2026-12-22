using Nexus.Application.Common;

namespace Nexus.Application.Notes;

/// <summary>
/// The current user's folders. The user is always the authenticated user from <c>ICurrentUser</c>, and another user's
/// folder is reported as not found. A change to the tree is all or nothing, and two changes at once can never leave
/// a folder inside itself.
/// </summary>
public interface INoteFolderService
{
    Task<ServiceResult<NoteFolderModel>> CreateAsync(CreateNoteFolderCommand command, CancellationToken cancellationToken);

    /// <summary>Replaces the name and the project state. The command carries the version that the caller read.</summary>
    Task<ServiceResult<NoteFolderModel>> UpdateAsync(Guid id, UpdateNoteFolderCommand command, CancellationToken cancellationToken);

    /// <summary>A move into the folder itself or into a folder inside it is refused.</summary>
    Task<ServiceResult<MovedItemModel>> MoveAsync(Guid id, MoveItemCommand command, CancellationToken cancellationToken);

    /// <summary>What deleting the folder would delete.</summary>
    Task<ServiceResult<FolderDeletionModel>> DeletionSummaryAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes the folder with every folder, note and attachment inside it, and says how many there were.</summary>
    Task<ServiceResult<FolderDeletionModel>> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>The current user's notes, with the same ownership rules as the folders.</summary>
public interface INoteService
{
    /// <summary>Every folder and note, without content.</summary>
    Task<NoteTreeModel> GetTreeAsync(CancellationToken cancellationToken);

    Task<ServiceResult<NoteModel>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ServiceResult<NoteModel>> CreateAsync(CreateNoteCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the title, content and project state. A stale version is a conflict and changes nothing. A document
    /// that refers to a file the note does not hold is a conflict with the code <c>attachment_missing</c>.
    /// </summary>
    Task<ServiceResult<SavedNoteModel>> SaveAsync(Guid id, SaveNoteCommand command, CancellationToken cancellationToken);

    Task<ServiceResult<MovedItemModel>> MoveAsync(Guid id, MoveItemCommand command, CancellationToken cancellationToken);

    /// <summary>Deletes the note and its attachments.</summary>
    Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Notes whose title or text holds the search text, by title.</summary>
    Task<ServiceResult<PagedResult<NoteSearchHitModel>>> SearchAsync(
        string? search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>
    /// For the Projects module: every folder and note that names a project which is about to be deleted is given the
    /// state "no project". It must run inside the caller's transaction, and refuses to run without one.
    /// </summary>
    Task ClearProjectAssociationsAsync(Guid projectId, CancellationToken cancellationToken);
}

/// <summary>The files of the current user's notes.</summary>
public interface INoteAttachmentService
{
    /// <summary>
    /// Stores a file with a note. Its type is decided from its content. The result is invalid on <c>file</c> for a
    /// type that is not accepted, and a conflict with the code <c>file_too_large</c> or
    /// <c>attachment_quota_exceeded</c> when a limit is passed.
    /// </summary>
    Task<ServiceResult<NoteAttachmentModel>> AddAsync(
        Guid noteId, string? fileName, byte[] data, CancellationToken cancellationToken);

    Task<ServiceResult<NoteAttachmentFile>> GetAsync(Guid noteId, Guid attachmentId, CancellationToken cancellationToken);

    /// <summary>Deletes the stored file.</summary>
    Task<ServiceResult> DeleteAsync(Guid noteId, Guid attachmentId, CancellationToken cancellationToken);
}
