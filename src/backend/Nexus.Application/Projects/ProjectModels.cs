using Nexus.Application.Common;
using Nexus.Domain.Projects;

namespace Nexus.Application.Projects;

/// <param name="KeyPrefixLocked">Whether tasks have been given keys with the prefix, which then cannot change.</param>
/// <param name="Kpis">Present only when the caller gave today's date, which some figures need.</param>
public sealed record ProjectModel(
    Guid Id,
    string Name,
    string? Description,
    ProjectStatus Status,
    string KeyPrefix,
    bool KeyPrefixLocked,
    DateOnly? TargetDate,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProjectProgress Progress,
    TaskStatusCounts StatusCounts,
    IReadOnlyList<KpiValue>? Kpis);

public sealed record TaskStatusCounts(int ToDo, int InProgress, int Blocked, int Done, int Cancelled)
{
    public static readonly TaskStatusCounts Empty = new(0, 0, 0, 0, 0);
}

/// <summary>How many of a project's tasks are done, leaving cancelled ones out. Counted on read, never stored.</summary>
public sealed record ProjectProgress(int TotalTasks, int CompletedTasks)
{
    public static readonly ProjectProgress Empty = new(0, 0);

    /// <summary>Whole-number percentage, rounded down, so 100 only when every task is done. 0 when there are no tasks.</summary>
    public int Percent => TotalTasks == 0 ? 0 : (int)(100L * CompletedTasks / TotalTasks);
}

public sealed record CreateProjectCommand(
    string? Name, string? Description, string? KeyPrefix = null, DateOnly? TargetDate = null);

/// <param name="KeyPrefix">Null keeps the current prefix.</param>
public sealed record UpdateProjectCommand(
    string? Name, string? Description, string? Version, string? KeyPrefix = null, DateOnly? TargetDate = null);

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
