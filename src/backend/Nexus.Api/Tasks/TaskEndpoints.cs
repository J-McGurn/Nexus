using Nexus.Api.Common;
using Nexus.Api.Security;
using Nexus.Application.Common;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Tasks;

/// <summary>The query of the task list. The values are strings so that a bad one is reported on its own field.</summary>
public sealed record TaskListParameters(
    string? Status,
    string? ProjectId,
    string? Priority,
    string? Due,
    string? Today,
    string? Q,
    string? Sort,
    string? Direction,
    string? Page,
    string? PageSize);

public static class TaskEndpoints
{
    private const string Category = "Nexus.Api.Tasks";

    /// <summary>Maps <c>/tasks</c>. Every endpoint needs authentication, and none takes a user identifier.</summary>
    public static RouteGroupBuilder MapTaskEndpoints(this RouteGroupBuilder api)
    {
        var tasks = api.MapGroup("/tasks")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        tasks.MapGet("", ListAsync)
            .WithName("ListTasks")
            .WithSummary("The current user's tasks, filtered, searched, sorted and paged.")
            .Produces<PagedResponse<TaskResponse>>()
            .ProducesValidationProblem();

        tasks.MapPost("", CreateAsync)
            .WithName("CreateTask")
            .WithSummary("Creates a task.")
            .Produces<TaskResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        tasks.MapGet("{id:guid}", GetAsync)
            .WithName("GetTask")
            .WithSummary("One task.")
            .Produces<TaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tasks.MapPut("{id:guid}", UpdateAsync)
            .WithName("UpdateTask")
            .WithSummary("Replaces a task's editable fields. Needs the current version.")
            .Produces<TaskResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapPost("{id:guid}/complete", CompleteAsync)
            .WithName("CompleteTask")
            .WithSummary("Completes a task. Repeating it changes nothing.")
            .Produces<TaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tasks.MapPost("{id:guid}/reopen", ReopenAsync)
            .WithName("ReopenTask")
            .WithSummary("Reopens a completed task. Repeating it changes nothing.")
            .Produces<TaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tasks.MapDelete("{id:guid}", DeleteAsync)
            .WithName("DeleteTask")
            .WithSummary("Deletes a task.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> ListAsync(
        [AsParameters] TaskListParameters parameters, ITaskService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var sort = QueryParsing.Enum(errors, "sort", "sort", parameters.Sort, TaskSortField.Created);

        TaskProjectFilter project = parameters.ProjectId switch
        {
            null => new TaskProjectFilter.Any(),
            "none" => new TaskProjectFilter.None(),
            var value when Guid.TryParse(value, out var id) => new TaskProjectFilter.Specific(id),
            _ => new TaskProjectFilter.Any(),
        };
        if (parameters.ProjectId is not (null or "none") && project is TaskProjectFilter.Any)
        {
            errors.Add("projectId", "The project must be an identifier or none.");
        }

        TaskPriorityFilter priority = parameters.Priority is null
            ? new TaskPriorityFilter.Any()
            : new TaskPriorityFilter.Only(
                QueryParsing.Enum(errors, "priority", "priority", parameters.Priority, TaskPriority.None));

        var query = new TaskListQuery(
            QueryParsing.Enum(errors, "status", "status", parameters.Status, TaskStatusFilter.All),
            project,
            priority,
            QueryParsing.Enum(errors, "due", "due date filter", parameters.Due, TaskDueWindow.Any),
            QueryParsing.Date(errors, "today", "date given as today", parameters.Today),
            parameters.Q,
            sort,
            QueryParsing.Direction(errors, parameters.Direction, DefaultDirection(sort)),
            QueryParsing.Page(errors, parameters.Page, parameters.PageSize));

        if (errors.HasErrors)
        {
            // Report the range and search errors in the same answer.
            query.Page.Validate(errors);
            TextRules.CheckSearch(errors, query.Search);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.ListAsync(query, cancellationToken);
        return result.ToHttp(page => PagedResponse<TaskResponse>.From(page, TaskResponse.From));
    }

    private static async Task<IResult> CreateAsync(
        CreateTaskRequest request, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (projectId, priority, dueDate) = ReadValues(errors, request.ProjectId, request.Priority, request.DueDate);
        if (errors.HasErrors)
        {
            TaskRules.Validate(errors, request.Title, request.Description, priority, dueDate);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateAsync(
            new CreateTaskCommand(request.Title, request.Description, projectId, priority, dueDate), cancellationToken);
        Log(loggerFactory, result, "created");
        return result.ToCreated(TaskResponse.From, task => $"{ApiRoutes.V1}/tasks/{task.Id}");
    }

    private static async Task<IResult> GetAsync(Guid id, ITaskService service, CancellationToken cancellationToken) =>
        (await service.GetAsync(id, cancellationToken)).ToHttp(TaskResponse.From);

    private static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateTaskRequest request,
        ITaskService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (projectId, priority, dueDate) = ReadValues(errors, request.ProjectId, request.Priority, request.DueDate);
        if (errors.HasErrors)
        {
            TaskRules.Validate(errors, request.Title, request.Description, priority, dueDate);
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.UpdateAsync(
            id,
            new UpdateTaskCommand(request.Title, request.Description, projectId, priority, dueDate, request.Version),
            cancellationToken);
        Log(loggerFactory, result, "updated");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> CompleteAsync(
        Guid id, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.CompleteAsync(id, cancellationToken);
        Log(loggerFactory, result, "completed");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> ReopenAsync(
        Guid id, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.ReopenAsync(id, cancellationToken);
        Log(loggerFactory, result, "reopened");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        if (result is ServiceResult.Ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Task {TaskId} deleted.", id);
        }

        return result.ToNoContent();
    }

    private static (Guid? ProjectId, TaskPriority? Priority, DateOnly? DueDate) ReadValues(
        ValidationErrors errors, string? projectId, string? priority, string? dueDate)
    {
        Guid? project = null;
        if (projectId is not null)
        {
            if (Guid.TryParse(projectId, out var id) && id != Guid.Empty)
            {
                project = id;
            }
            else
            {
                errors.Add("projectId", TaskRules.InvalidProjectMessage);
            }
        }

        TaskPriority? chosen = priority is null
            ? null
            : QueryParsing.Enum(errors, "priority", "priority", priority, TaskPriority.None);

        return (project, chosen, QueryParsing.Date(errors, "dueDate", "due date", dueDate));
    }

    // The useful rows come first: newest, alphabetical, soonest due and most important.
    private static SortDirection DefaultDirection(TaskSortField sort) =>
        sort is TaskSortField.Title or TaskSortField.DueDate ? SortDirection.Ascending : SortDirection.Descending;

    // The identifier and the outcome only. Titles, descriptions and search text are never logged.
    private static void Log(ILoggerFactory loggerFactory, ServiceResult<TaskModel> result, string outcome)
    {
        if (result is ServiceResult<TaskModel>.Ok ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Task {TaskId} {Outcome}.", ok.Value.Id, outcome);
        }
    }
}
