using Nexus.Api.Common;
using Nexus.Application.Projects;
using Nexus.Domain.Projects;

namespace Nexus.Api.Projects;

/// <summary>The request bodies carry the editable fields only: no identifier, owner or status is read.</summary>
public sealed record CreateProjectRequest(string? Name, string? Description);

public sealed record UpdateProjectRequest(string? Name, string? Description, string? Version);

public sealed record ProjectProgressResponse(int TotalTasks, int CompletedTasks, int Percent);

public sealed record ProjectResponse(
    Guid Id,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProjectProgressResponse Progress)
{
    public static ProjectResponse From(ProjectModel model) =>
        new(
            model.Id,
            model.Name,
            model.Description,
            EnumNames<ProjectStatus>.Name(model.Status),
            model.CreatedUtc,
            model.UpdatedUtc,
            model.ArchivedUtc,
            model.Version,
            new ProjectProgressResponse(model.Progress.TotalTasks, model.Progress.CompletedTasks, model.Progress.Percent));
}
