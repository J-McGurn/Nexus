using System.Globalization;
using Nexus.Domain.Ownership;

namespace Nexus.Domain.Tasks;

/// <summary>An editable field of a task. Every change to one is recorded in the task's history.</summary>
public enum TaskField
{
    Title,
    Description,
    Priority,
    DueDate,
    Project,
    StartDate,
}

/// <summary>
/// A change to one editable field. For <see cref="TaskField.Project"/> the values are identifiers, which the service
/// replaces with the projects' names before recording them.
/// </summary>
public sealed record TaskFieldChange(TaskField Field, string? OldValue, string? NewValue);

/// <summary>An accepted move.</summary>
public sealed record TaskStatusChange(TaskMove Move, TaskItemStatus From, TaskItemStatus To, string? Reason);

/// <summary>
/// A task of one user, optionally belonging to one of that user's projects. It has a key that never changes, and a
/// status that changes only by a move of the workflow. State changes take the current time and report what changed.
/// </summary>
public sealed class TaskItem : IOwnedByUser
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const int ReasonMaxLength = 500;

    /// <summary>The allowed range of a task's dates. It catches typing mistakes and is wide enough for any real use.</summary>
    public static readonly DateOnly DateMinimum = new(2000, 1, 1);

    public static readonly DateOnly DateMaximum = new(2100, 12, 31);

    private TaskItem()
    {
        Title = null!;
        KeyPrefix = null!;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid? ProjectId { get; private set; }

    /// <summary>With <see cref="KeyNumber"/>, the task's key. Both are fixed when the task is created.</summary>
    public string KeyPrefix { get; private set; }

    public int KeyNumber { get; private set; }

    public string Key => string.Create(CultureInfo.InvariantCulture, $"{KeyPrefix}-{KeyNumber}");

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public TaskItemStatus Status { get; private set; }

    /// <summary>The open status a blocked task had. It has a value exactly when the task is blocked.</summary>
    public TaskItemStatus? StatusBeforeBlock { get; private set; }

    /// <summary>Why the task is blocked or cancelled. It has a value exactly in those two states.</summary>
    public string? StatusReason { get; private set; }

    public int Priority { get; private set; }

    /// <summary>When work is meant to start: a calendar date, never after the due date.</summary>
    public DateOnly? StartDate { get; private set; }

    /// <summary>A calendar date with no time and no time zone.</summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>When the task was done. It has a value exactly when the task is done.</summary>
    public DateTimeOffset? CompletedUtc { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    public static TaskItem Create(
        Guid ownerId,
        Guid? projectId,
        string keyPrefix,
        int keyNumber,
        string title,
        string? description,
        int priority,
        DateOnly? dueDate,
        DateTimeOffset now,
        DateOnly? startDate = null)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A task needs an owner.", nameof(ownerId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyNumber, 1);
        Guard(projectId, title, description, priority, startDate, dueDate);

        return new TaskItem
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            ProjectId = projectId,
            KeyPrefix = keyPrefix,
            KeyNumber = keyNumber,
            Title = title,
            Description = description,
            Status = TaskItemStatus.ToDo,
            Priority = priority,
            StartDate = startDate,
            DueDate = dueDate,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
    }

    /// <summary>Replaces the editable fields, and returns what changed. Nothing changes when nothing differs.</summary>
    public IReadOnlyList<TaskFieldChange> Update(
        string title,
        string? description,
        Guid? projectId,
        int priority,
        DateOnly? dueDate,
        DateTimeOffset now,
        DateOnly? startDate = null)
    {
        Guard(projectId, title, description, priority, startDate, dueDate);

        var changes = new List<TaskFieldChange>();
        Note(changes, TaskField.Title, Title, title);
        Note(changes, TaskField.Description, Description, description);
        Note(changes, TaskField.Priority, Text(Priority), Text(priority));
        Note(changes, TaskField.StartDate, Text(StartDate), Text(startDate));
        Note(changes, TaskField.DueDate, Text(DueDate), Text(dueDate));
        Note(changes, TaskField.Project, ProjectId?.ToString(), projectId?.ToString());
        if (changes.Count == 0)
        {
            return changes;
        }

        Title = title;
        Description = description;
        ProjectId = projectId;
        Priority = priority;
        StartDate = startDate;
        DueDate = dueDate;
        UpdatedUtc = now;
        return changes;
    }

    /// <summary>Takes the task out of its project. It keeps its key.</summary>
    public TaskFieldChange? Unlink(DateTimeOffset now)
    {
        if (ProjectId is not { } previous)
        {
            return null;
        }

        ProjectId = null;
        UpdatedUtc = now;
        return new TaskFieldChange(TaskField.Project, previous.ToString(), null);
    }

    public IReadOnlyList<AllowedMove> AllowedMoves() => TaskWorkflow.From(Status, StatusBeforeBlock);

    /// <summary>
    /// Applies a move when the workflow allows it from the current status, and returns what happened. Returns null,
    /// and changes nothing, when it is not allowed.
    /// </summary>
    public TaskStatusChange? Move(TaskMove move, string? reason, DateTimeOffset now)
    {
        var allowed = AllowedMoves().FirstOrDefault(candidate => candidate.Move == move);
        if (allowed is null)
        {
            return null;
        }

        if (allowed.NeedsReason)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (reason.Length > ReasonMaxLength)
            {
                throw new ArgumentException($"A reason has at most {ReasonMaxLength} characters.", nameof(reason));
            }
        }

        var from = Status;
        StatusBeforeBlock = allowed.To == TaskItemStatus.Blocked ? from : null;
        StatusReason = allowed.NeedsReason ? reason : null;
        Status = allowed.To;
        CompletedUtc = allowed.To == TaskItemStatus.Done ? now : null;
        UpdatedUtc = now;
        return new TaskStatusChange(move, from, allowed.To, StatusReason);
    }

    private static void Note(List<TaskFieldChange> changes, TaskField field, string? oldValue, string? newValue)
    {
        if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
        {
            changes.Add(new TaskFieldChange(field, oldValue, newValue));
        }
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Guard(
        Guid? projectId, string title, string? description, int priority, DateOnly? startDate, DateOnly? dueDate)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("A project reference cannot be empty.", nameof(projectId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (title.Length > TitleMaxLength)
        {
            throw new ArgumentException($"A task title has at most {TitleMaxLength} characters.", nameof(title));
        }

        if (description is { Length: > DescriptionMaxLength })
        {
            throw new ArgumentException($"A task description has at most {DescriptionMaxLength} characters.", nameof(description));
        }

        if (!TaskPriorities.IsValid(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        if (dueDate is { } due && (due < DateMinimum || due > DateMaximum))
        {
            throw new ArgumentOutOfRangeException(nameof(dueDate), "The due date is outside the allowed range.");
        }

        if (startDate is { } start && (start < DateMinimum || start > DateMaximum || start > dueDate))
        {
            throw new ArgumentOutOfRangeException(nameof(startDate), "The start date is outside the allowed range.");
        }
    }
}
