using Nexus.Application.Common;
using Nexus.Domain.Projects;

namespace Nexus.Application.Projects;

public sealed record ProjectModel(
    Guid Id,
    string Name,
    string? Description,
    ProjectStatus Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProjectProgress Progress);

/// <summary>How many of a project's tasks are completed. It is counted when the project is read and never stored.</summary>
public sealed record ProjectProgress(int TotalTasks, int CompletedTasks)
{
    public static readonly ProjectProgress Empty = new(0, 0);

    /// <summary>Whole-number percentage, rounded down, so 100 only when every task is completed. 0 when there are no tasks.</summary>
    public int Percent => TotalTasks == 0 ? 0 : (int)(100L * CompletedTasks / TotalTasks);
}

public sealed record CreateProjectCommand(string? Name, string? Description);

public sealed record UpdateProjectCommand(string? Name, string? Description, string? Version);

public enum ProjectStatusFilter
{
    Active,
    Archived,
    All,
}

public enum ProjectSortField
{
    Name,
    Created,
    Updated,
}

/// <param name="Search">Matches a part of the name, ignoring case. Empty means no search.</param>
public sealed record ProjectListQuery(
    ProjectStatusFilter Status, ProjectSortField Sort, SortDirection Direction, string? Search, PageRequest Page);
