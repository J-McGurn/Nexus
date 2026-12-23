using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexus.Api.Tests.Support;
using Nexus.Application.Common;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Projects;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Runs an action once, just before the first command that contains the given text.</summary>
internal sealed class BeforeCommandInterceptor(string commandText, Func<Task> action) : DbCommandInterceptor
{
    private int _ran;

    private async ValueTask RunAsync(DbCommand command)
    {
        if (command.CommandText.Contains(commandText, StringComparison.Ordinal) && Interlocked.Exchange(ref _ran, 1) == 0)
        {
            await action();
        }
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await RunAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await RunAsync(command);
        return result;
    }
}

internal sealed class CommandCountingInterceptor : DbCommandInterceptor
{
    public int Count { get; private set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count++;
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// Deleting a project (all or nothing, and only through the Tasks module), changes that race, and the progress that
/// is derived from the tasks.
/// </summary>
public sealed class ProjectTaskOperationTests : IDisposable
{
    private const string DeleteProjects = "DELETE FROM \"Projects\"";

    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<long> LinkedTasksAsync(Guid projectId) =>
        (long)(await Sql.ScalarAsync("""SELECT count(*) FROM "Tasks" WHERE "ProjectId" = $1""", projectId))!;

    private static async Task<long> ProjectCountAsync(Guid projectId) =>
        (long)(await Sql.ScalarAsync("""SELECT count(*) FROM "Projects" WHERE "Id" = $1""", projectId))!;

    // --- Deletion ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Deleting_a_project_keeps_its_tasks_unlinked_and_touches_no_other_task()
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, _) = await _factory.NewUserAsync();
        var doomed = await a.CreateProjectAsync("Doomed");
        var kept = await a.CreateProjectAsync("Kept");
        var open = await a.CreateTaskAsync("Open", doomed.Id, 1, "2027-01-01", "Text");
        var done = await a.CompleteTaskAsync((await a.CreateTaskAsync("Done", doomed.Id)).Id);
        var elsewhere = await a.CreateTaskAsync("Elsewhere", kept.Id);
        var theirs = await b.CreateTaskAsync("Theirs", (await b.CreateProjectAsync("B's")).Id);

        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"{ProjectsPath}/{doomed.Id}")).StatusCode);

        var openAfter = await a.GetTaskAsync(open.Id);
        var doneAfter = await a.GetTaskAsync(done.Id);
        Assert.Equal((null, null, 1, "Text"), (openAfter.ProjectId, openAfter.ProjectName, openAfter.Priority, openAfter.Description));
        Assert.Equal(open.Key, openAfter.Key);
        Assert.True(openAfter.UpdatedUtc > open.UpdatedUtc);
        Assert.NotEqual(open.Version, openAfter.Version);
        Assert.Equal((null, "done", done.CompletedUtc), (doneAfter.ProjectId, doneAfter.Status, doneAfter.CompletedUtc));
        Assert.Equal(elsewhere, await a.GetTaskAsync(elsewhere.Id));
        Assert.Equal(theirs, await b.GetTaskAsync(theirs.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await a.DeleteAsync($"{ProjectsPath}/{doomed.Id}")).StatusCode);
    }

    [Fact]
    public async Task If_the_project_cannot_be_deleted_its_tasks_stay_linked()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);
        var failure = new BeforeCommandInterceptor(DeleteProjects, () => throw new InvalidOperationException("Simulated failure."));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(failure));

        await Assert.ThrowsAsync<InvalidOperationException>(() => DataLayer.ProjectService(db, owner).DeleteAsync(project, Ct));

        Assert.Equal(1, await LinkedTasksAsync(project));
        Assert.Equal(1, await ProjectCountAsync(project));
    }

    [Fact]
    public async Task A_task_linked_while_the_project_is_being_deleted_makes_it_a_conflict_and_nothing_changes()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);
        // Another connection links a task after the unlink and before the delete.
        var race = new BeforeCommandInterceptor(DeleteProjects, () => DataLayer.TaskOfAsync(owner, project));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(race));

        var result = await DataLayer.ProjectService(db, owner).DeleteAsync(project, Ct);

        Assert.IsType<ServiceResult.Conflict>(result);
        Assert.Equal(2, await LinkedTasksAsync(project));
        Assert.Equal(1, await ProjectCountAsync(project));
    }

    [Fact]
    public async Task The_api_answers_the_same_race_with_409_and_the_conflict_code()
    {
        Guid project = default, owner = default;
        var race = new BeforeCommandInterceptor(DeleteProjects, () => DataLayer.TaskOfAsync(owner, project));
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services =>
            {
                services.RemoveAll<DbContextOptions<NexusDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<NexusDbContext>>();
                services.AddNexusDbContext(TestDatabase.ConnectionString, options =>
                {
                    TestDatabase.ConfigureModel(options);
                    options.AddInterceptors(race);
                });
            },
        };
        var (client, userId) = await factory.NewUserAsync();
        owner = userId;
        project = (await client.CreateProjectAsync("Busy")).Id;

        var response = await client.DeleteAsync($"{ProjectsPath}/{project}");

        var problem = await response.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
        Assert.Equal("concurrency_conflict", problem.GetProperty("code").GetString());
    }

    // --- The module boundary (the Projects module changes tasks only through the Tasks module) -------------------

    [Fact]
    public async Task Tasks_are_unlinked_only_inside_a_transaction()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);
        await using var db = DataLayer.Context(owner);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => DataLayer.TaskService(db, owner).UnlinkFromProjectAsync(project, Ct));

        Assert.Equal(1, await LinkedTasksAsync(project));
    }

    [Fact]
    public async Task Unlinking_touches_only_the_callers_own_tasks()
    {
        var owner = await DataLayer.NewUserAsync();
        var other = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);
        await using var db = DataLayer.Context(other);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);

        Assert.Equal(0, await DataLayer.TaskService(db, other).UnlinkFromProjectAsync(project, Ct));
        await transaction.CommitAsync(Ct);

        Assert.Equal(1, await LinkedTasksAsync(project));
    }

    [Fact]
    public async Task Deleting_a_project_asks_the_tasks_module_to_unlink_within_the_same_transaction()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await using var db = DataLayer.Context(owner);
        var spy = new SpyTaskService(db);
        var service = new ProjectService(
            db, new FixedCurrentUser(owner), TimeProvider.System, spy, DataLayer.TaskKeys(db, owner),
            DataLayer.NoteService(db, owner));

        Assert.IsType<ServiceResult.Ok>(await service.DeleteAsync(project, Ct));

        Assert.Equal([(project, true)], spy.Unlinks);
    }

    private sealed class SpyTaskService(NexusDbContext db) : ITaskService
    {
        public List<(Guid ProjectId, bool InTransaction)> Unlinks { get; } = [];

        public Task<int> UnlinkFromProjectAsync(Guid projectId, CancellationToken cancellationToken)
        {
            Unlinks.Add((projectId, db.Database.CurrentTransaction is not null));
            return Task.FromResult(0);
        }

        public Task<ServiceResult<PagedResult<TaskModel>>> ListAsync(TaskListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult<TaskModel>> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult<TaskModel>> CreateAsync(CreateTaskCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult<TaskModel>> UpdateAsync(Guid id, UpdateTaskCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult<TaskModel>> MoveAsync(Guid id, MoveTaskCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ServiceResult<TaskModel>> SetDueDateAsync(Guid id, DateOnly? dueDate, string? version, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // --- Changes that race ----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_move_that_loses_a_race_is_judged_again_against_the_new_state()
    {
        var owner = await DataLayer.NewUserAsync();
        var task = await DataLayer.TaskOfAsync(owner);
        var race = new BeforeCommandInterceptor(
            "UPDATE \"Tasks\"", () => Sql.ExecuteAsync("""UPDATE "Tasks" SET "Title" = 'Renamed meanwhile' WHERE "Id" = $1""", task));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(race));

        var result = await DataLayer.TaskService(db, owner).MoveAsync(task, new MoveTaskCommand(TaskMove.Start, null), Ct);

        var started = Assert.IsType<ServiceResult<TaskModel>.Ok>(result).Value;
        Assert.Equal(("Renamed meanwhile", TaskItemStatus.InProgress), (started.Title, started.Status));
    }

    [Fact]
    public async Task A_move_that_no_longer_fits_after_a_race_is_refused_and_leaves_no_history()
    {
        var owner = await DataLayer.NewUserAsync();
        var task = await DataLayer.TaskOfAsync(owner);
        // Someone else starts the task between the load and the save.
        var race = new BeforeCommandInterceptor(
            "UPDATE \"Tasks\"", () => Sql.ExecuteAsync("""UPDATE "Tasks" SET "Status" = 1 WHERE "Id" = $1""", task));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(race));

        var result = await DataLayer.TaskService(db, owner).MoveAsync(task, new MoveTaskCommand(TaskMove.Start, null), Ct);

        Assert.Equal("move_not_allowed", Assert.IsType<ServiceResult<TaskModel>.Conflict>(result).Code);
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "TaskHistory" WHERE "TaskId" = $1""", task));
    }

    [Fact]
    public async Task An_update_that_loses_a_race_after_the_version_check_is_a_conflict()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner, "Original");
        var version = (string)(await Sql.ScalarAsync("""SELECT xmin::text FROM "Projects" WHERE "Id" = $1""", project))!;
        var race = new BeforeCommandInterceptor(
            "UPDATE \"Projects\"", () => Sql.ExecuteAsync("""UPDATE "Projects" SET "Name" = 'Theirs' WHERE "Id" = $1""", project));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(race));

        var result = await DataLayer.ProjectService(db, owner).UpdateAsync(project, new UpdateProjectCommand("Mine", null, version), Ct);

        Assert.IsType<ServiceResult<ProjectModel>.Conflict>(result);
        Assert.Equal("Theirs", await Sql.ScalarAsync("""SELECT "Name" FROM "Projects" WHERE "Id" = $1""", project));
    }

    [Fact]
    public async Task A_task_whose_project_vanishes_while_it_is_saved_is_refused_on_the_project_field()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        var race = new BeforeCommandInterceptor(
            "UPDATE \"TaskKeySpaces\"", () => Sql.ExecuteAsync("""DELETE FROM "Projects" WHERE "Id" = $1""", project));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(race));

        var result = await DataLayer.TaskService(db, owner).CreateAsync(new CreateTaskCommand("Late", null, project), Ct);

        var invalid = Assert.IsType<ServiceResult<TaskModel>.Invalid>(result);
        Assert.Equal(["projectId"], invalid.Errors.Keys);
    }

    // --- Progress -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Progress_follows_the_tasks_leaving_cancelled_ones_out_also_when_archived()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Tracked");

        async Task AssertProgressAsync(int total, int completed, int percent)
        {
            var expected = new ProgressDto(total, completed, percent);
            Assert.Equal(expected, (await client.GetProjectAsync(project.Id)).Progress);
            Assert.Equal(expected, Assert.Single((await client.ListProjectsAsync("?status=all")).Items).Progress);
        }

        await AssertProgressAsync(0, 0, 0);
        var first = await client.CreateTaskAsync("1", project.Id);
        var second = await client.CreateTaskAsync("2", project.Id);
        var third = await client.CreateTaskAsync("3", project.Id);
        await client.CompleteTaskAsync(first.Id);
        await AssertProgressAsync(3, 1, 33);
        await client.CompleteTaskAsync(second.Id);
        await AssertProgressAsync(3, 2, 66);
        await client.MoveTaskAsync(third.Id, "cancel", "why");
        await AssertProgressAsync(2, 2, 100);
        await client.MoveTaskAsync(third.Id, "reopen");
        await AssertProgressAsync(3, 2, 66);
        await client.DeleteAsync($"{TasksPath}/{third.Id}");
        await AssertProgressAsync(2, 2, 100);
        await client.PostAsync($"{ProjectsPath}/{project.Id}/archive");
        await AssertProgressAsync(2, 2, 100);
    }

    [Fact]
    public async Task The_project_list_costs_the_same_number_of_queries_however_many_projects_it_shows()
    {
        async Task<int> QueriesAsync(int projects)
        {
            var owner = await DataLayer.NewUserAsync();
            for (var i = 0; i < projects; i++)
            {
                await DataLayer.TaskOfAsync(owner, await DataLayer.ProjectOfAsync(owner));
            }

            var counter = new CommandCountingInterceptor();
            await using var db = DataLayer.Context(owner, options => options.AddInterceptors(counter));
            var query = new ProjectListQuery(ProjectStatusFilter.All, ProjectSortField.Name, SortDirection.Ascending, null, new PageRequest());
            var result = Assert.IsType<ServiceResult<PagedResult<ProjectModel>>.Ok>(
                await DataLayer.ProjectService(db, owner).ListAsync(query, Ct));
            Assert.Equal(projects, result.Value.Items.Count);
            Assert.All(result.Value.Items, p => Assert.Equal(1, p.Progress.TotalTasks));
            return counter.Count;
        }

        var one = await QueriesAsync(1);

        Assert.Equal(3, one); // The count, the page and one grouped query for the status counts.
        Assert.Equal(one, await QueriesAsync(20));
    }

    [Fact]
    public async Task A_page_of_tasks_with_project_names_costs_two_queries()
    {
        var owner = await DataLayer.NewUserAsync();
        for (var i = 0; i < 10; i++)
        {
            await DataLayer.TaskOfAsync(owner, await DataLayer.ProjectOfAsync(owner, $"Project {i}"));
        }

        var counter = new CommandCountingInterceptor();
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(counter));
        var query = new TaskListQuery(
            [], new TaskProjectFilter.Any(), null, TaskDueWindow.Any, null, null,
            TaskSortField.Default, SortDirection.Ascending, new PageRequest());

        var result = Assert.IsType<ServiceResult<PagedResult<TaskModel>>.Ok>(await DataLayer.TaskService(db, owner).ListAsync(query, Ct));

        Assert.Equal(10, result.Value.Items.Count(t => t.ProjectName is not null));
        Assert.Equal(2, counter.Count);
    }
}
