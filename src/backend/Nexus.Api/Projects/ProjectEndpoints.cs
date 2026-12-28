using Nexus.Api.Common;
using Nexus.Api.Security;
using Nexus.Application.Common;
using Nexus.Application.Projects;

namespace Nexus.Api.Projects;

/// <summary>The query of the project list. The values are strings so that a bad one is reported on its own field.</summary>
public sealed record ProjectListParameters(
    string? Status, string? Sort, string? Direction, string? Q, string? Page, string? PageSize);

public static class ProjectEndpoints
{
    private const string Category = "Nexus.Api.Projects";

    /// <summary>Maps <c>/projects</c>. Every endpoint needs authentication, and none takes a user identifier.</summary>
    public static RouteGroupBuilder MapProjectEndpoints(this RouteGroupBuilder api)
    {
        var projects = api.MapGroup("/projects")
            .RequireAuthorization()
            .AddEndpointFilter<NoStoreEndpointFilter>();

        projects.MapGet("", ListAsync)
            .WithName("ListProjects")
            .WithSummary("The current user's projects, filtered, sorted and paged.")
            .Produces<PagedResponse<ProjectResponse>>()
            .ProducesValidationProblem();

        projects.MapPost("", CreateAsync)
            .WithName("CreateProject")
            .WithSummary("Creates a project.")
            .Produces<ProjectResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        projects.MapGet("key-suggestion", SuggestKeyAsync)
            .WithName("SuggestProjectKey")
            .WithSummary("A free key prefix for a project of the given name.")
            .Produces<KeySuggestionResponse>();

        projects.MapGet("{id:guid}", GetAsync)
            .WithName("GetProject")
            .WithSummary("One project, with its progress and, when today's date is given, its key figures.")
            .Produces<ProjectResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPut("{id:guid}", UpdateAsync)
            .WithName("UpdateProject")
            .WithSummary("Replaces a project's editable fields. Needs the current version.")
            .Produces<ProjectResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        projects.MapPost("{id:guid}/target-date", SetTargetDateAsync)
            .WithName("SetProjectTargetDate")
            .WithSummary("Changes only a project's target date. Needs the current version.")
            .Produces<ProjectResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        projects.MapPost("{id:guid}/archive", ArchiveAsync)
            .WithName("ArchiveProject")
            .WithSummary("Archives a project. Repeating it changes nothing.")
            .Produces<ProjectResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("{id:guid}/unarchive", UnarchiveAsync)
            .WithName("UnarchiveProject")
            .WithSummary("Makes an archived project active again. Repeating it changes nothing.")
            .Produces<ProjectResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapDelete("{id:guid}", DeleteAsync)
            .WithName("DeleteProject")
            .WithSummary("Deletes a project and keeps its tasks, which no longer belong to a project.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> ListAsync(
        [AsParameters] ProjectListParameters parameters, IProjectService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var sort = QueryParsing.Enum(errors, "sort", "sort", parameters.Sort, ProjectSortField.Name);
        var query = new ProjectListQuery(
            QueryParsing.Enum(errors, "status", "status", parameters.Status, ProjectStatusFilter.Active),
            sort,
            QueryParsing.Direction(errors, parameters.Direction, SortDirection.Ascending),
            parameters.Q,
            QueryParsing.Page(errors, parameters.Page, parameters.PageSize));

        if (errors.HasErrors)
        {
            // Report the range and search errors in the same answer.
            query.Page.Validate(errors);
            TextRules.CheckSearch(errors, query.Search);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.ListAsync(query, cancellationToken);
        return result.ToHttp(page => PagedResponse<ProjectResponse>.From(page, ProjectResponse.From));
    }

    private static async Task<IResult> SuggestKeyAsync(string? name, IProjectService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(new KeySuggestionResponse(await service.SuggestKeyPrefixAsync(name, cancellationToken)));

    private static async Task<IResult> CreateAsync(
        CreateProjectRequest request, IProjectService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var targetDate = QueryParsing.Date(errors, "targetDate", "target date", request.TargetDate);
        if (errors.HasErrors)
        {
            ProjectRules.Validate(errors, request.Name, request.Description, request.KeyPrefix, targetDate);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.CreateAsync(
            new CreateProjectCommand(request.Name, request.Description, request.KeyPrefix, targetDate), cancellationToken);
        Log(loggerFactory, result, "created");
        return result.ToCreated(ProjectResponse.From, project => $"{ApiRoutes.V1}/projects/{project.Id}");
    }

    private static async Task<IResult> GetAsync(
        Guid id, string? today, IProjectService service, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var date = QueryParsing.Date(errors, "today", "date given as today", today);
        if (errors.HasErrors)
        {
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        return (await service.GetAsync(id, date, cancellationToken)).ToHttp(ProjectResponse.From);
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateProjectRequest request,
        IProjectService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var targetDate = QueryParsing.Date(errors, "targetDate", "target date", request.TargetDate);
        if (errors.HasErrors)
        {
            ProjectRules.Validate(errors, request.Name, request.Description, request.KeyPrefix, targetDate);
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.UpdateAsync(
            id,
            new UpdateProjectCommand(request.Name, request.Description, request.Version, request.KeyPrefix, targetDate),
            cancellationToken);
        Log(loggerFactory, result, "updated");
        return result.ToHttp(ProjectResponse.From);
    }

    private static async Task<IResult> SetTargetDateAsync(
        Guid id,
        SetTargetDateRequest request,
        IProjectService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var targetDate = QueryParsing.Date(errors, "targetDate", "target date", request.TargetDate);
        if (errors.HasErrors)
        {
            TextRules.RequireVersion(errors, request.Version);
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }

        var result = await service.SetTargetDateAsync(id, targetDate, request.Version, cancellationToken);
        Log(loggerFactory, result, "updated");
        return result.ToHttp(ProjectResponse.From);
    }

    private static async Task<IResult> ArchiveAsync(
        Guid id, IProjectService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.ArchiveAsync(id, cancellationToken);
        Log(loggerFactory, result, "archived");
        return result.ToHttp(ProjectResponse.From);
    }

    private static async Task<IResult> UnarchiveAsync(
        Guid id, IProjectService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.UnarchiveAsync(id, cancellationToken);
        Log(loggerFactory, result, "unarchived");
        return result.ToHttp(ProjectResponse.From);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, IProjectService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        if (result is ServiceResult.Ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Project {ProjectId} deleted.", id);
        }

        return result.ToNoContent();
    }

    // The identifier and the outcome only. Names and descriptions are never logged.
    private static void Log(ILoggerFactory loggerFactory, ServiceResult<ProjectModel> result, string outcome)
    {
        if (result is ServiceResult<ProjectModel>.Ok ok)
        {
            loggerFactory.CreateLogger(Category).LogInformation("Project {ProjectId} {Outcome}.", ok.Value.Id, outcome);
        }
    }
}
