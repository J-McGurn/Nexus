using Nexus.Domain.Ownership;

namespace Nexus.Domain.Tasks;

/// <summary>
/// A task of one user, optionally belonging to one of that user's projects. The database enforces that the project
/// has the same owner. State changes take the current time and report whether anything changed.
/// </summary>
public sealed class TaskItem : IOwnedByUser
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;

    /// <summary>The allowed range of a due date. It catches typing mistakes and is wide enough for any real use.</summary>
    public static readonly DateOnly DueDateMinimum = new(2000, 1, 1);

    public static readonly DateOnly DueDateMaximum = new(2100, 12, 31);

    private TaskItem()
    {
        Title = null!;
    }

    private TaskItem(
        Guid ownerId, Guid? projectId, string title, string? description, TaskPriority priority, DateOnly? dueDate, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        ProjectId = projectId;
        Title = title;
        Description = description;
        Status = TaskItemStatus.Open;
        Priority = priority;
        DueDate = dueDate;
        CreatedUtc = now;
        UpdatedUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid? ProjectId { get; private set; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public TaskItemStatus Status { get; private set; }

    public TaskPriority Priority { get; private set; }

    /// <summary>A calendar date with no time and no time zone.</summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>When the task was completed. It has a value exactly when the task is completed.</summary>
    public DateTimeOffset? CompletedUtc { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    public static TaskItem Create(
        Guid ownerId, Guid? projectId, string title, string? description, TaskPriority priority, DateOnly? dueDate, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A task needs an owner.", nameof(ownerId));
        }

        Guard(projectId, title, description, priority, dueDate);
        return new TaskItem(ownerId, projectId, title, description, priority, dueDate, now);
    }

    public bool Update(
        string title, string? description, Guid? projectId, TaskPriority priority, DateOnly? dueDate, DateTimeOffset now)
    {
        Guard(projectId, title, description, priority, dueDate);
        if (title == Title && description == Description && projectId == ProjectId && priority == Priority && dueDate == DueDate)
        {
            return false;
        }

        Title = title;
        Description = description;
        ProjectId = projectId;
        Priority = priority;
        DueDate = dueDate;
        UpdatedUtc = now;
        return true;
    }

    public bool Complete(DateTimeOffset now)
    {
        if (Status == TaskItemStatus.Completed)
        {
            return false;
        }

        Status = TaskItemStatus.Completed;
        CompletedUtc = now;
        UpdatedUtc = now;
        return true;
    }

    public bool Reopen(DateTimeOffset now)
    {
        if (Status == TaskItemStatus.Open)
        {
            return false;
        }

        Status = TaskItemStatus.Open;
        CompletedUtc = null;
        UpdatedUtc = now;
        return true;
    }

    private static void Guard(Guid? projectId, string title, string? description, TaskPriority priority, DateOnly? dueDate)
    {
        if (!Enum.IsDefined(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        if (dueDate is { } due && (due < DueDateMinimum || due > DueDateMaximum))
        {
            throw new ArgumentOutOfRangeException(nameof(dueDate), "The due date is outside the allowed range.");
        }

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
    }
}
