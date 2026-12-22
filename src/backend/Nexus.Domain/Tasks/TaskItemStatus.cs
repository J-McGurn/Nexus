namespace Nexus.Domain.Tasks;

/// <summary>
/// Where a task is in the workflow. The values are in workflow order and are stored as numbers, so that sorting by
/// status follows the workflow. Not named <c>TaskStatus</c>, which the runtime already uses.
/// </summary>
public enum TaskItemStatus
{
    ToDo = 0,
    InProgress = 1,
    Blocked = 2,
    Done = 3,
    Cancelled = 4,
}
