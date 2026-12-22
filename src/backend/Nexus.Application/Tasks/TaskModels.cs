using Nexus.Application.Common;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Tasks;

/// <param name="Moves">The moves the workflow allows from the current status.</param>
public sealed record TaskModel(
    Guid Id,
    string Key,
    string Title,
    string? Description,
    TaskItemStatus Status,
    string? StatusReason,
    int Priority,
    DateOnly? StartDate,
    DateOnly? DueDate,
    Guid? ProjectId,
    string? ProjectName,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version,
    IReadOnlyList<AllowedMove> Moves);

/// <param name="Priority">Null means <see cref="TaskPriorities.Default"/>.</param>
public sealed record CreateTaskCommand(
    string? Title, string? Description, Guid? ProjectId, int? Priority = null, DateOnly? DueDate = null, DateOnly? StartDate = null);

public sealed record UpdateTaskCommand(
    string? Title,
    string? Description,
    Guid? ProjectId,
    int? Priority,
    DateOnly? DueDate,
    string? Version,
    DateOnly? StartDate = null);

/// <param name="Reason">Required to block or cancel, and ignored by the other moves.</param>
public sealed record MoveTaskCommand(TaskMove Move, string? Reason);

/// <summary>Which tasks to list by their project.</summary>
public abstract record TaskProjectFilter
{
    public sealed record Any : TaskProjectFilter;

    /// <summary>Tasks that belong to no project.</summary>
    public sealed record None : TaskProjectFilter;

    public sealed record Specific(Guid ProjectId) : TaskProjectFilter;
}

/// <summary>A window of due dates, relative to the date that the caller says is today.</summary>
public enum TaskDueWindow
{
    Any,

    /// <summary>Open tasks that were due before today.</summary>
    Overdue,

    Today,

    /// <summary>Due after today.</summary>
    Upcoming,

    /// <summary>No due date.</summary>
    None,

    /// <summary>Open tasks that are overdue or due within seven days, today included.</summary>
    Attention,
}

public enum TaskSortField
{
    /// <summary>Priority, then due date with undated tasks last, then key.</summary>
    Default,
    Key,
    Title,
    Status,
    Priority,
    DueDate,
    Project,
    Created,
}

/// <param name="Statuses">Empty means every status.</param>
/// <param name="Today">The caller's local date. Required for the windows that are relative to today.</param>
/// <param name="Search">Matches a part of the title or the key, ignoring case. Empty means no search.</param>
public sealed record TaskListQuery(
    IReadOnlyList<TaskItemStatus> Statuses,
    TaskProjectFilter Project,
    int? Priority,
    TaskDueWindow Due,
    DateOnly? Today,
    string? Search,
    TaskSortField Sort,
    SortDirection Direction,
    PageRequest Page);

/// <summary>A change recorded in a task's history, with the task it happened to.</summary>
/// <param name="FromStatus">For a move.</param>
/// <param name="ToStatus">For a move.</param>
public sealed record HistoryModel(
    Guid Id,
    Guid TaskId,
    string TaskKey,
    string TaskTitle,
    TaskHistoryKind Kind,
    TaskField? Field,
    string? OldValue,
    string? NewValue,
    TaskMove? Move,
    TaskItemStatus? FromStatus,
    TaskItemStatus? ToStatus,
    string? Reason,
    string? ProjectName,
    int? Priority,
    DateTimeOffset OccurredUtc);

public sealed record CommentModel(Guid Id, string Text, DateTimeOffset CreatedUtc, DateTimeOffset? EditedUtc, string Version);

/// <summary>One entry of the combined list of a task's comments and changes. Exactly one of the two is set.</summary>
public sealed record FeedItem(CommentModel? Comment, HistoryModel? Change);
