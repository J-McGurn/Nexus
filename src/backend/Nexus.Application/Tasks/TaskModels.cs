using Nexus.Application.Common;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Tasks;

public sealed record TaskModel(
    Guid Id,
    string Title,
    string? Description,
    TaskItemStatus Status,
    TaskPriority Priority,
    DateOnly? DueDate,
    Guid? ProjectId,
    string? ProjectName,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version);

/// <param name="Priority">Null means <see cref="TaskPriority.None"/>.</param>
public sealed record CreateTaskCommand(
    string? Title, string? Description, Guid? ProjectId, TaskPriority? Priority = null, DateOnly? DueDate = null);

public sealed record UpdateTaskCommand(
    string? Title, string? Description, Guid? ProjectId, TaskPriority? Priority, DateOnly? DueDate, string? Version);

public enum TaskStatusFilter
{
    All,
    Open,
    Completed,
}

/// <summary>Which tasks to list by their project.</summary>
public abstract record TaskProjectFilter
{
    public sealed record Any : TaskProjectFilter;

    /// <summary>Tasks that belong to no project.</summary>
    public sealed record None : TaskProjectFilter;

    public sealed record Specific(Guid ProjectId) : TaskProjectFilter;
}

public abstract record TaskPriorityFilter
{
    public sealed record Any : TaskPriorityFilter;

    public sealed record Only(TaskPriority Priority) : TaskPriorityFilter;
}

/// <summary>A window of due dates, relative to the date that the caller says is today.</summary>
public enum TaskDueWindow
{
    Any,

    /// <summary>Open tasks that were due before today. A completed task is never overdue.</summary>
    Overdue,

    Today,

    /// <summary>Due after today.</summary>
    Upcoming,

    /// <summary>No due date.</summary>
    None,
}

public enum TaskSortField
{
    Created,
    Title,
    DueDate,
    Priority,
}

/// <param name="Today">The caller's local date. Required for the windows that are relative to today.</param>
/// <param name="Search">Matches a part of the title, ignoring case. Empty means no search.</param>
public sealed record TaskListQuery(
    TaskStatusFilter Status,
    TaskProjectFilter Project,
    TaskPriorityFilter Priority,
    TaskDueWindow Due,
    DateOnly? Today,
    string? Search,
    TaskSortField Sort,
    SortDirection Direction,
    PageRequest Page);
