using Nexus.Application.Common;

namespace Nexus.Application.Tasks;

/// <summary>
/// The current user's tasks. The user is always the authenticated user from <c>ICurrentUser</c>. A project that a
/// command names must be one of that user's projects.
/// </summary>
public interface ITaskService
{
    Task<ServiceResult<PagedResult<TaskModel>>> ListAsync(TaskListQuery query, CancellationToken cancellationToken);

    Task<ServiceResult<TaskModel>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ServiceResult<TaskModel>> CreateAsync(CreateTaskCommand command, CancellationToken cancellationToken);

    /// <summary>Replaces the editable fields. The command carries the version that the caller read.</summary>
    Task<ServiceResult<TaskModel>> UpdateAsync(Guid id, UpdateTaskCommand command, CancellationToken cancellationToken);

    /// <summary>Repeating the request changes nothing.</summary>
    Task<ServiceResult<TaskModel>> CompleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Repeating the request changes nothing.</summary>
    Task<ServiceResult<TaskModel>> ReopenAsync(Guid id, CancellationToken cancellationToken);

    Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// For the Projects module: takes the current user's tasks out of a project that is about to be deleted, and
    /// returns how many there were. It must run inside the caller's transaction, and refuses to run without one, so
    /// that the tasks are never unlinked unless the whole operation succeeds.
    /// </summary>
    Task<int> UnlinkFromProjectAsync(Guid projectId, CancellationToken cancellationToken);
}
