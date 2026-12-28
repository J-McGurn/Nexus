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

        tasks.MapPost("{id:guid}/due-date", SetDueDateAsync)
            .WithName("SetTaskDueDate")
            .WithSummary("Changes only a task's due date. Needs the current version.")
            .Produces<TaskResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapPost("{id:guid}/moves", MoveAsync)
            .WithName("MoveTask")
            .WithSummary("Moves a task through the workflow. It is the only way its status changes.")
            .Produces<TaskResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapGet("{id:guid}/history", HistoryAsync)
            .WithName("GetTaskHistory")
            .WithSummary("The changes to a task, newest first.")
            .Produces<PagedResponse<HistoryResponse>>();

        tasks.MapGet("{id:guid}/feed", FeedAsync)
            .WithName("GetTaskFeed")
            .WithSummary("A task's comments and changes together, newest first.")
            .Produces<PagedResponse<FeedResponse>>();

        tasks.MapGet("{id:guid}/comments", CommentsAsync)
            .WithName("ListTaskComments")
            .WithSummary("A task's comments, newest first.")
            .Produces<PagedResponse<CommentResponse>>();

        tasks.MapPost("{id:guid}/comments", AddCommentAsync)
            .WithName("AddTaskComment")
            .WithSummary("Adds a comment.")
            .Produces<CommentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        tasks.MapPut("{id:guid}/comments/{commentId:guid}", EditCommentAsync)
            .WithName("EditTaskComment")
            .WithSummary("Changes a comment's text. Needs its current version.")
            .Produces<CommentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapDelete("{id:guid}/comments/{commentId:guid}", DeleteCommentAsync)
            .WithName("DeleteTaskComment")
            .WithSummary("Deletes a comment.")
            .Produces(StatusCodes.Status204NoContent);

        tasks.MapDelete("{id:guid}", DeleteAsync)
            .WithName("DeleteTask")
            .WithSummary("Deletes a task.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // A project's recent activity is made of its tasks' history, so this module serves it.
        api.MapGroup("/projects")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>()
            .MapGet("{id:guid}/activity", ProjectHistoryAsync)
            .WithName("GetProjectActivity")
            .WithSummary("The changes to a project's tasks, newest first.")
            .Produces<PagedResponse<HistoryResponse>>();

        return api;
    }

    private static async Task<IResult> ListAsync(
        [AsParameters] TaskListParameters parameters, ITaskService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var sort = parameters.Sort is null
            ? TaskSortField.Default
            : QueryParsing.Enum(errors, "sort", "sort", parameters.Sort, TaskSortField.Default);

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

        int? priority = null;
        if (parameters.Priority is { } given)
        {
            if (given is ['1' or '2' or '3' or '4' or '5'])
            {
                priority = given[0] - '0';
            }
            else
            {
                errors.Add("priority", "The priority must be a number from 1 to 5.");
            }
        }

        var query = new TaskListQuery(
            Statuses(errors, parameters.Status),
            project,
            priority,
            QueryParsing.Enum(errors, "due", "due date filter", parameters.Due, TaskDueWindow.Any),
            QueryParsing.Date(errors, "today", "date given as today", parameters.Today),
            parameters.Q,
            sort,
            QueryParsing.Direction(
                errors, parameters.Direction, sort == TaskSortField.Created ? SortDirection.Descending : SortDirection.Ascending),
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

    // "open" (to do, in progress and blocked), "all", or status names separated by commas. All by default.
    private static List<TaskItemStatus> Statuses(ValidationErrors errors, string? value)
    {
        switch (value)
        {
            case null or "all":
                return [];
            case "open":
                return [TaskItemStatus.ToDo, TaskItemStatus.InProgress, TaskItemStatus.Blocked];
        }

        var statuses = new List<TaskItemStatus>();
        foreach (var name in value.Split(','))
        {
            if (EnumNames<TaskItemStatus>.TryParse(name, out var status))
            {
                statuses.Add(status);
            }
            else
            {
                errors.Add("status", $"The status must be open, all, or any of: {EnumNames<TaskItemStatus>.List}.");
                return [];
            }
        }

        return statuses;
    }

    private static async Task<IResult> CreateAsync(
        CreateTaskRequest request, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (projectId, dueDate, startDate) = ReadValues(errors, request.ProjectId, request.DueDate, request.StartDate);
        if (errors.HasErrors)
        {
            TaskRules.Validate(errors, request.Title, request.Description, request.Priority, startDate, dueDate);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateAsync(
            new CreateTaskCommand(request.Title, request.Description, projectId, request.Priority, dueDate, startDate),
            cancellationToken);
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
        var (projectId, dueDate, startDate) = ReadValues(errors, request.ProjectId, request.DueDate, request.StartDate);
        if (errors.HasErrors)
        {
            TaskRules.Validate(errors, request.Title, request.Description, request.Priority, startDate, dueDate);
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.UpdateAsync(
            id,
            new UpdateTaskCommand(
                request.Title, request.Description, projectId, request.Priority, dueDate, request.Version, startDate),
            cancellationToken);
        Log(loggerFactory, result, "updated");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> SetDueDateAsync(
        Guid id, SetDueDateRequest request, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var dueDate = QueryParsing.Date(errors, "dueDate", "due date", request.DueDate);
        if (errors.HasErrors)
        {
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.SetDueDateAsync(id, dueDate, request.Version, cancellationToken);
        Log(loggerFactory, result, "updated");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> MoveAsync(
        Guid id, MoveTaskRequest request, ITaskService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        if (request.Move is null || !EnumNames<TaskMove>.TryParse(request.Move, out var move))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["move"] = [$"The move must be one of: {EnumNames<TaskMove>.List}."],
            });
        }

        var result = await service.MoveAsync(id, new MoveTaskCommand(move, request.Reason), cancellationToken);
        Log(loggerFactory, result, "moved");
        return result.ToHttp(TaskResponse.From);
    }

    private static async Task<IResult> HistoryAsync(
        Guid id, string? page, string? pageSize, ITaskActivityService service, CancellationToken cancellationToken) =>
        await PagedAsync(
            page, pageSize, request => service.HistoryAsync(id, request, cancellationToken), HistoryResponse.From);

    private static async Task<IResult> ProjectHistoryAsync(
        Guid id, string? page, string? pageSize, ITaskActivityService service, CancellationToken cancellationToken) =>
        await PagedAsync(
            page, pageSize, request => service.ProjectHistoryAsync(id, request, cancellationToken), HistoryResponse.From);

    private static async Task<IResult> FeedAsync(
        Guid id, string? page, string? pageSize, ITaskActivityService service, CancellationToken cancellationToken) =>
        await PagedAsync(page, pageSize, request => service.FeedAsync(id, request, cancellationToken), FeedResponse.From);

    private static async Task<IResult> CommentsAsync(
        Guid id, string? page, string? pageSize, ITaskActivityService service, CancellationToken cancellationToken) =>
        await PagedAsync(page, pageSize, request => service.CommentsAsync(id, request, cancellationToken), CommentResponse.From);

    private static async Task<IResult> AddCommentAsync(
        Guid id, CommentRequest request, ITaskActivityService service, CancellationToken cancellationToken) =>
        (await service.AddCommentAsync(id, request.Text, cancellationToken))
            .ToCreated(CommentResponse.From, comment => $"{ApiRoutes.V1}/tasks/{id}/comments/{comment.Id}");

    private static async Task<IResult> EditCommentAsync(
        Guid id, Guid commentId, UpdateCommentRequest request, ITaskActivityService service, CancellationToken cancellationToken) =>
        (await service.EditCommentAsync(id, commentId, request.Text, request.Version, cancellationToken))
            .ToHttp(CommentResponse.From);

    private static async Task<IResult> DeleteCommentAsync(
        Guid id, Guid commentId, ITaskActivityService service, CancellationToken cancellationToken) =>
        (await service.DeleteCommentAsync(id, commentId, cancellationToken)).ToNoContent();

    private static async Task<IResult> PagedAsync<TModel, TResponse>(
        string? page,
        string? pageSize,
        Func<PageRequest, Task<ServiceResult<PagedResult<TModel>>>> load,
        Func<TModel, TResponse> map)
    {
        var errors = new ValidationErrors();
        var request = QueryParsing.Page(errors, page, pageSize);
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        return (await load(request)).ToHttp(result => PagedResponse<TResponse>.From(result, map));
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

    private static (Guid? ProjectId, DateOnly? DueDate, DateOnly? StartDate) ReadValues(
        ValidationErrors errors, string? projectId, string? dueDate, string? startDate)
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

        return (
            project,
            QueryParsing.Date(errors, "dueDate", "due date", dueDate),
            QueryParsing.Date(errors, "startDate", "start date", startDate));
    }

    // The identifier and the outcome only. Titles, descriptions and search text are never logged.
    private static void Log(ILoggerFactory loggerFactory, ServiceResult<TaskModel> result, string outcome)
    {
        if (result is ServiceResult<TaskModel>.Ok ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Task {TaskId} {Outcome}.", ok.Value.Id, outcome);
        }
    }
}
