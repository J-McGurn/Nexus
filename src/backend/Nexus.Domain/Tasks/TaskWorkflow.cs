namespace Nexus.Domain.Tasks;

/// <summary>A named change from one status to another. It is the only way a task's status changes.</summary>
public enum TaskMove
{
    Start,
    Complete,
    Block,
    Cancel,

    /// <summary>Return to To do, the reverse of <see cref="Start"/>.</summary>
    Return,

    /// <summary>The reverse of <see cref="Complete"/>, and of <see cref="Cancel"/>.</summary>
    Reopen,

    Unblock,
}

/// <summary>Where a move is offered: forwards on the main path, backwards, or in the list of other moves.</summary>
public enum MoveControl
{
    Next,
    Previous,
    More,
}

/// <param name="NeedsReason">Whether the person must say why.</param>
public sealed record AllowedMove(TaskMove Move, TaskItemStatus To, MoveControl Control, bool NeedsReason);

/// <summary>
/// The one definition of which moves are allowed. The server enforces it, and sends the allowed moves with each task,
/// so that the client never keeps a list of its own.
/// </summary>
public static class TaskWorkflow
{
    private static readonly AllowedMove Block = new(TaskMove.Block, TaskItemStatus.Blocked, MoveControl.More, NeedsReason: true);
    private static readonly AllowedMove Cancel = new(TaskMove.Cancel, TaskItemStatus.Cancelled, MoveControl.More, NeedsReason: true);

    /// <summary>Open means not finished and not dropped.</summary>
    public static bool IsOpen(TaskItemStatus status) =>
        status is TaskItemStatus.ToDo or TaskItemStatus.InProgress or TaskItemStatus.Blocked;

    /// <param name="status">The task's status.</param>
    /// <param name="beforeBlock">The status a blocked task had, which Unblock returns it to.</param>
    public static IReadOnlyList<AllowedMove> From(TaskItemStatus status, TaskItemStatus? beforeBlock) => status switch
    {
        TaskItemStatus.ToDo =>
        [
            new(TaskMove.Start, TaskItemStatus.InProgress, MoveControl.Next, NeedsReason: false),
            Block,
            Cancel,
        ],
        TaskItemStatus.InProgress =>
        [
            new(TaskMove.Complete, TaskItemStatus.Done, MoveControl.Next, NeedsReason: false),
            new(TaskMove.Return, TaskItemStatus.ToDo, MoveControl.Previous, NeedsReason: false),
            Block,
            Cancel,
        ],
        TaskItemStatus.Blocked =>
        [
            new(TaskMove.Unblock, beforeBlock ?? TaskItemStatus.ToDo, MoveControl.Previous, NeedsReason: false),
            Cancel,
        ],
        TaskItemStatus.Done => [new(TaskMove.Reopen, TaskItemStatus.InProgress, MoveControl.Previous, NeedsReason: false)],
        TaskItemStatus.Cancelled => [new(TaskMove.Reopen, TaskItemStatus.ToDo, MoveControl.Previous, NeedsReason: false)],
        _ => [],
    };
}
