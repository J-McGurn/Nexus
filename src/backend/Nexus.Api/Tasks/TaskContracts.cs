using Nexus.Api.Common;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Tasks;

/// <summary>
/// The request bodies carry the editable fields only: no identifier, owner, key or status is read. <c>ProjectId</c>
/// is the one reference to another record, and the server checks that it is one of the caller's projects.
/// </summary>
public sealed record CreateTaskRequest(
    string? Title, string? Description, string? ProjectId, int? Priority, string? DueDate, string? StartDate);

public sealed record UpdateTaskRequest(
    string? Title, string? Description, string? ProjectId, int? Priority, string? DueDate, string? StartDate, string? Version);

/// <summary>A status changes only by naming a move.</summary>
/// <summary>Changes only the due date.</summary>
public sealed record SetDueDateRequest(string? DueDate, string? Version);

public sealed record MoveTaskRequest(string? Move, string? Reason);

public sealed record CommentRequest(string? Text);

public sealed record UpdateCommentRequest(string? Text, string? Version);

public sealed record MoveResponse(string Move, string To, string Control, bool NeedsReason);

public sealed record TaskResponse(
    Guid Id,
    string Key,
    string Title,
    string? Description,
    string Status,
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
    IReadOnlyList<MoveResponse> Moves)
{
    public static TaskResponse From(TaskModel model) =>
        new(
            model.Id,
            model.Key,
            model.Title,
            model.Description,
            EnumNames<TaskItemStatus>.Name(model.Status),
            model.StatusReason,
            model.Priority,
            model.StartDate,
            model.DueDate,
            model.ProjectId,
            model.ProjectName,
            model.CompletedUtc,
            model.CreatedUtc,
            model.UpdatedUtc,
            model.Version,
            [.. model.Moves.Select(m => new MoveResponse(
                EnumNames<TaskMove>.Name(m.Move),
                EnumNames<TaskItemStatus>.Name(m.To),
                EnumNames<MoveControl>.Name(m.Control),
                m.NeedsReason))]);
}

/// <summary>For a move the values are status names. For an edit they are the values as text.</summary>
public sealed record HistoryResponse(
    Guid Id,
    Guid TaskId,
    string TaskKey,
    string TaskTitle,
    string Kind,
    string? Field,
    string? OldValue,
    string? NewValue,
    string? Move,
    string? Reason,
    string? ProjectName,
    int? Priority,
    DateTimeOffset OccurredUtc)
{
    public static HistoryResponse From(HistoryModel model) =>
        new(
            model.Id,
            model.TaskId,
            model.TaskKey,
            model.TaskTitle,
            EnumNames<TaskHistoryKind>.Name(model.Kind),
            model.Field is { } field ? EnumNames<TaskField>.Name(field) : null,
            model.FromStatus is { } from ? EnumNames<TaskItemStatus>.Name(from) : model.OldValue,
            model.ToStatus is { } to ? EnumNames<TaskItemStatus>.Name(to) : model.NewValue,
            model.Move is { } move ? EnumNames<TaskMove>.Name(move) : null,
            model.Reason,
            model.ProjectName,
            model.Priority,
            model.OccurredUtc);
}

public sealed record CommentResponse(Guid Id, string Text, DateTimeOffset CreatedUtc, DateTimeOffset? EditedUtc, string Version)
{
    public static CommentResponse From(CommentModel model) =>
        new(model.Id, model.Text, model.CreatedUtc, model.EditedUtc, model.Version);
}

/// <summary>One entry of the combined list: <c>comment</c> or <c>change</c>, as <c>type</c> says.</summary>
public sealed record FeedResponse(string Type, CommentResponse? Comment, HistoryResponse? Change)
{
    public static FeedResponse From(FeedItem item) => item.Comment is { } comment
        ? new("comment", CommentResponse.From(comment), null)
        : new("change", null, HistoryResponse.From(item.Change!));
}
