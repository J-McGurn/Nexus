using Nexus.Api.Common;
using Nexus.Application.Projects;
using Nexus.Domain.Projects;

namespace Nexus.Api.Projects;

/// <summary>The request bodies carry the editable fields only: no identifier, owner or status is read.</summary>
public sealed record CreateProjectRequest(string? Name, string? Description, string? KeyPrefix, string? TargetDate);

public sealed record UpdateProjectRequest(string? Name, string? Description, string? KeyPrefix, string? TargetDate, string? Version);

/// <summary>Changes only the target date.</summary>
public sealed record SetTargetDateRequest(string? TargetDate, string? Version);

public sealed record ProjectProgressResponse(int TotalTasks, int CompletedTasks, int Percent);

public sealed record StatusCountsResponse(int ToDo, int InProgress, int Blocked, int Done, int Cancelled);

public sealed record KpiResponse(string Key, string Title, string Format, int Value, string? Detail);

public sealed record KeySuggestionResponse(string Prefix);

/// <param name="Kpis">Present on one project's read when the request gives today's date.</param>
public sealed record ProjectResponse(
    Guid Id,
    string Name,
    string? Description,
    string Status,
    string KeyPrefix,
    bool KeyPrefixLocked,
    DateOnly? TargetDate,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProjectProgressResponse Progress,
    StatusCountsResponse StatusCounts,
    IReadOnlyList<KpiResponse>? Kpis)
{
    public static ProjectResponse From(ProjectModel model) =>
        new(
            model.Id,
            model.Name,
            model.Description,
            EnumNames<ProjectStatus>.Name(model.Status),
            model.KeyPrefix,
            model.KeyPrefixLocked,
            model.TargetDate,
            model.CreatedUtc,
            model.UpdatedUtc,
            model.ArchivedUtc,
            model.Version,
            new ProjectProgressResponse(model.Progress.TotalTasks, model.Progress.CompletedTasks, model.Progress.Percent),
            new StatusCountsResponse(
                model.StatusCounts.ToDo, model.StatusCounts.InProgress, model.StatusCounts.Blocked,
                model.StatusCounts.Done, model.StatusCounts.Cancelled),
            model.Kpis?
                .Select(k => new KpiResponse(k.Key, k.Title, EnumNames<KpiFormat>.Name(k.Format), k.Value, k.Detail))
                .ToList());
}
