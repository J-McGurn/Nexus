using Nexus.Application.Common;

namespace Nexus.Application.Tasks;

/// <summary>
/// The current user's tasks. The user is always the authenticated user from <c>ICurrentUser</c>. A project that a
/// command names must be one of that user's projects. Every change to a task's editable fields and every move is
/// recorded in its history, in the same transaction.
/// </summary>
public interface ITaskService
{
    Task<ServiceResult<PagedResult<TaskModel>>> ListAsync(TaskListQuery query, CancellationToken cancellationToken);

    Task<ServiceResult<TaskModel>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ServiceResult<TaskModel>> CreateAsync(CreateTaskCommand command, CancellationToken cancellationToken);

    /// <summary>Replaces the editable fields. The command carries the version that the caller read.</summary>
    Task<ServiceResult<TaskModel>> UpdateAsync(Guid id, UpdateTaskCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the task through the workflow. A move that is not allowed from the current status is a conflict and
    /// changes nothing.
    /// </summary>
    Task<ServiceResult<TaskModel>> MoveAsync(Guid id, MoveTaskCommand command, CancellationToken cancellationToken);

    Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Changes only the due date, as a drag on the calendar does. It needs the version that the caller read, and is
    /// recorded in the history like any other edit.
    /// </summary>
    Task<ServiceResult<TaskModel>> SetDueDateAsync(
        Guid id, DateOnly? dueDate, string? version, CancellationToken cancellationToken);

    /// <summary>
    /// For the Projects module: takes the current user's tasks out of a project that is about to be deleted, and
    /// returns how many there were. It must run inside the caller's transaction, and refuses to run without one, so
    /// that the tasks are never unlinked unless the whole operation succeeds.
    /// </summary>
    Task<int> UnlinkFromProjectAsync(Guid projectId, CancellationToken cancellationToken);
}

/// <summary>A task's comments and history. Another user's task is not found.</summary>
public interface ITaskActivityService
{
    Task<ServiceResult<PagedResult<HistoryModel>>> HistoryAsync(Guid taskId, PageRequest page, CancellationToken cancellationToken);

    /// <summary>The changes to the tasks now in a project, newest first.</summary>
    Task<ServiceResult<PagedResult<HistoryModel>>> ProjectHistoryAsync(Guid projectId, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Comments and changes together, newest first.</summary>
    Task<ServiceResult<PagedResult<FeedItem>>> FeedAsync(Guid taskId, PageRequest page, CancellationToken cancellationToken);

    Task<ServiceResult<PagedResult<CommentModel>>> CommentsAsync(Guid taskId, PageRequest page, CancellationToken cancellationToken);

    Task<ServiceResult<CommentModel>> AddCommentAsync(Guid taskId, string? text, CancellationToken cancellationToken);

    Task<ServiceResult<CommentModel>> EditCommentAsync(
        Guid taskId, Guid commentId, string? text, string? version, CancellationToken cancellationToken);

    Task<ServiceResult> DeleteCommentAsync(Guid taskId, Guid commentId, CancellationToken cancellationToken);
}

/// <summary>
/// The numbering of task keys, for the Tasks module and, through this interface, the Projects module, which chooses
/// prefixes. Every method that writes must run inside the caller's transaction.
/// </summary>
public interface ITaskKeys
{
    Task<bool> IsTakenAsync(string prefix, CancellationToken cancellationToken);

    /// <summary>Whether any task has been given a number with this prefix.</summary>
    Task<bool> HasIssuedAsync(string prefix, CancellationToken cancellationToken);

    /// <summary>Claims a prefix. It fails on the database's unique key if someone else claimed it meanwhile.</summary>
    Task ReserveAsync(string prefix, CancellationToken cancellationToken);

    /// <summary>Gives a prefix back, only if no number was ever issued with it.</summary>
    Task ReleaseUnusedAsync(string prefix, CancellationToken cancellationToken);

    Task<int> NextNumberAsync(string prefix, CancellationToken cancellationToken);
}
