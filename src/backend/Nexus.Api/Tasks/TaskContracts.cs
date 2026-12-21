using Nexus.Api.Common;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Tasks;

/// <summary>
/// The request bodies carry the editable fields only: no identifier or owner is read. <c>ProjectId</c> is the one
/// reference to another record, and the server checks that it is one of the caller's projects.
/// </summary>
public sealed record CreateTaskRequest(string? Title, string? Description, string? ProjectId, string? Priority, string? DueDate);

public sealed record UpdateTaskRequest(
    string? Title, string? Description, string? ProjectId, string? Priority, string? DueDate, string? Version);

public sealed record TaskResponse(
    Guid Id,
    string Title,
    string? Description,
    string Status,
    string Priority,
    DateOnly? DueDate,
    Guid? ProjectId,
    string? ProjectName,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version)
{
    public static TaskResponse From(TaskModel model) =>
        new(
            model.Id,
            model.Title,
            model.Description,
            EnumNames<TaskItemStatus>.Name(model.Status),
            EnumNames<TaskPriority>.Name(model.Priority),
            model.DueDate,
            model.ProjectId,
            model.ProjectName,
            model.CompletedUtc,
            model.CreatedUtc,
            model.UpdatedUtc,
            model.Version);
}
