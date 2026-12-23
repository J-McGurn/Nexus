using Nexus.Application.Common;

namespace Nexus.Application.Projects;

/// <summary>
/// The current user's projects. The user is always the authenticated user from <c>ICurrentUser</c>, so no method
/// takes an owner or user identifier, and another user's project is reported as not found.
/// </summary>
public interface IProjectService
{
    Task<ServiceResult<PagedResult<ProjectModel>>> ListAsync(ProjectListQuery query, CancellationToken cancellationToken);

    /// <param name="today">The caller's local date. With it, the project comes with its key figures.</param>
    Task<ServiceResult<ProjectModel>> GetAsync(Guid id, DateOnly? today, CancellationToken cancellationToken);

    Task<ServiceResult<ProjectModel>> CreateAsync(CreateProjectCommand command, CancellationToken cancellationToken);

    /// <summary>Replaces the editable fields. The command carries the version that the caller read.</summary>
    Task<ServiceResult<ProjectModel>> UpdateAsync(Guid id, UpdateProjectCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Changes only the target date, as a drag on the calendar does. It needs the version that the caller read.
    /// </summary>
    Task<ServiceResult<ProjectModel>> SetTargetDateAsync(
        Guid id, DateOnly? targetDate, string? version, CancellationToken cancellationToken);

    /// <summary>Repeating the request changes nothing.</summary>
    Task<ServiceResult<ProjectModel>> ArchiveAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Repeating the request changes nothing.</summary>
    Task<ServiceResult<ProjectModel>> UnarchiveAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes the project and keeps its tasks, which no longer belong to a project. All or nothing.</summary>
    Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A free key prefix for a project of this name.</summary>
    Task<string> SuggestKeyPrefixAsync(string? name, CancellationToken cancellationToken);
}
