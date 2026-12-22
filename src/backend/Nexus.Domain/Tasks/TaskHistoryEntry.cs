using System.Globalization;
using Nexus.Domain.Ownership;

namespace Nexus.Domain.Tasks;

public enum TaskHistoryKind
{
    Created,
    Edited,
    Moved,
}

/// <summary>One recorded change to a task. Values are stored as text, as they were at the time.</summary>
public sealed class TaskHistoryEntry : IOwnedByUser, IAppendOnly
{
    private TaskHistoryEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid TaskId { get; private set; }

    public TaskHistoryKind Kind { get; private set; }

    /// <summary>The field that was edited. Null for creation and for a move.</summary>
    public TaskField? Field { get; private set; }

    /// <summary>The value before. For a move, the status before.</summary>
    public string? OldValue { get; private set; }

    /// <summary>The value after. For a move, the status after. For creation, the title.</summary>
    public string? NewValue { get; private set; }

    public TaskMove? Move { get; private set; }

    /// <summary>The reason given with a move that needs one.</summary>
    public string? Reason { get; private set; }

    /// <summary>For creation only: the project the task was created in.</summary>
    public string? CreatedProjectName { get; private set; }

    /// <summary>For creation only: the task's priority.</summary>
    public int? CreatedPriority { get; private set; }

    public DateTimeOffset OccurredUtc { get; private set; }

    public static TaskHistoryEntry Created(TaskItem task, string? projectName, DateTimeOffset now)
    {
        var entry = For(task, TaskHistoryKind.Created, now);
        entry.NewValue = task.Title;
        entry.CreatedProjectName = projectName;
        entry.CreatedPriority = task.Priority;
        return entry;
    }

    public static TaskHistoryEntry Edited(TaskItem task, TaskFieldChange change, DateTimeOffset now)
    {
        var entry = For(task, TaskHistoryKind.Edited, now);
        entry.Field = change.Field;
        entry.OldValue = change.OldValue;
        entry.NewValue = change.NewValue;
        return entry;
    }

    public static TaskHistoryEntry Moved(TaskItem task, TaskStatusChange change, DateTimeOffset now)
    {
        var entry = For(task, TaskHistoryKind.Moved, now);
        entry.Move = change.Move;
        entry.OldValue = Name(change.From);
        entry.NewValue = Name(change.To);
        entry.Reason = change.Reason;
        return entry;
    }

    private static string Name(TaskItemStatus status) => ((int)status).ToString(CultureInfo.InvariantCulture);

    private static TaskHistoryEntry For(TaskItem task, TaskHistoryKind kind, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        OwnerId = task.OwnerId,
        TaskId = task.Id,
        Kind = kind,
        OccurredUtc = now,
    };
}
