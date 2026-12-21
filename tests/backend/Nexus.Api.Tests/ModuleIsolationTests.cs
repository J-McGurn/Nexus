using System.Net;
using Npgsql;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>
/// Cross-user isolation of projects and tasks, with two real users. Every attempt acts as B against A's records,
/// and A's data is then checked with SQL, not through the code under test.
/// </summary>
public sealed class ModuleIsolationTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static async Task<object?[]> RowAsync(string table, Guid id) =>
        Assert.Single(await Sql.QueryAsync($"""SELECT *, xmin::text FROM "{table}" WHERE "Id" = $1""", id));

    [Theory]
    [InlineData("GET", "")]
    [InlineData("PUT", "")]
    [InlineData("DELETE", "")]
    [InlineData("POST", "/archive")]
    [InlineData("POST", "/unarchive")]
    public async Task Another_users_project_is_404_exactly_like_a_missing_one_and_is_left_alone(string method, string suffix)
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, _) = await _factory.NewUserAsync();
        var project = await a.CreateProjectAsync("A's secret project");
        var task = await a.CreateTaskAsync("A's task", project.Id);
        if (suffix == "/unarchive")
        {
            await a.PostAsync($"{ProjectsPath}/{project.Id}/archive");
        }

        var before = await RowAsync("Projects", project.Id);
        object? body = method == "PUT" ? new { name = "Taken", version = before[^1] } : method == "POST" ? new { } : null;

        var other = await b.SendAsync(new HttpMethod(method), $"{ProjectsPath}/{project.Id}{suffix}", body);
        var missing = await b.SendAsync(new HttpMethod(method), $"{ProjectsPath}/{Guid.NewGuid()}{suffix}", body);

        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await missing.NormalisedBodyAsync(), await other.NormalisedBodyAsync());
        Assert.Equal(before, await RowAsync("Projects", project.Id));
        Assert.Equal(project.Id, (await a.GetTaskAsync(task.Id)).ProjectId);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("PUT", "")]
    [InlineData("DELETE", "")]
    [InlineData("POST", "/complete")]
    [InlineData("POST", "/reopen")]
    public async Task Another_users_task_is_404_exactly_like_a_missing_one_and_is_left_alone(string method, string suffix)
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, _) = await _factory.NewUserAsync();
        var task = await a.CreateTaskAsync("A's secret task");
        if (suffix == "/reopen")
        {
            await a.CompleteTaskAsync(task.Id);
        }

        var before = await RowAsync("Tasks", task.Id);
        object? body = method == "PUT" ? new { title = "Taken", version = before[^1] } : method == "POST" ? new { } : null;

        var other = await b.SendAsync(new HttpMethod(method), $"{TasksPath}/{task.Id}{suffix}", body);
        var missing = await b.SendAsync(new HttpMethod(method), $"{TasksPath}/{Guid.NewGuid()}{suffix}", body);

        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await missing.NormalisedBodyAsync(), await other.NormalisedBodyAsync());
        Assert.Equal(before, await RowAsync("Tasks", task.Id));
    }

    [Fact]
    public async Task Lists_search_filters_and_sorting_never_show_another_users_records()
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, _) = await _factory.NewUserAsync();
        var project = await a.CreateProjectAsync("Shared words");
        await a.CreateTaskAsync("Shared words", project.Id, "high", DateTime.UtcNow.ToString("yyyy-MM-dd"));
        var mine = await b.CreateProjectAsync("Shared words");
        var myTask = await b.CreateTaskAsync("Shared words");
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");

        foreach (var query in new[] { "", "?status=all", "?q=shared", "?sort=name", "?status=all&sort=updated" })
        {
            Assert.Equal([mine.Id], (await b.ListProjectsAsync(query)).Items.Select(p => p.Id));
        }

        foreach (var query in new[]
        {
            "", "?q=shared", "?sort=priority", "?sort=dueDate", "?status=open", "?projectId=none",
        })
        {
            var result = await b.ListTasksAsync(query);
            Assert.Equal([myTask.Id], result.Items.Select(t => t.Id));
            Assert.Equal(1, result.TotalCount);
        }

        Assert.Empty((await b.ListTasksAsync("?priority=high")).Items);
        Assert.Empty((await b.ListTasksAsync($"?due=today&today={today}")).Items);
        Assert.Equal(0, (await b.GetProjectAsync(mine.Id)).Progress.TotalTasks);
    }

    [Fact]
    public async Task An_owner_user_or_identifier_in_a_body_changes_nothing_about_whose_record_it_is()
    {
        var (a, aId) = await _factory.NewUserAsync();
        var (b, bId) = await _factory.NewUserAsync();
        var project = await a.CreateProjectAsync("A's");
        var task = await a.CreateTaskAsync("A's");

        var forgedProject = await (await b.PostAsync(ProjectsPath, new { name = "B's", id = project.Id, ownerId = aId, userId = aId }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        var forgedTask = await (await b.PostAsync(TasksPath, new { title = "B's", id = task.Id, ownerId = aId, userId = aId }))
            .ReadAsync<TaskDto>(HttpStatusCode.Created);
        await b.PutAsync($"{ProjectsPath}/{forgedProject.Id}", new { name = "Still B's", ownerId = aId, version = forgedProject.Version });
        await b.PutAsync($"{TasksPath}/{forgedTask.Id}", new { title = "Still B's", ownerId = aId, version = forgedTask.Version });

        Assert.NotEqual(project.Id, forgedProject.Id);
        Assert.NotEqual(task.Id, forgedTask.Id);
        Assert.Equal(bId, await Sql.ScalarAsync("""SELECT "OwnerId" FROM "Projects" WHERE "Id" = $1""", forgedProject.Id));
        Assert.Equal(bId, await Sql.ScalarAsync("""SELECT "OwnerId" FROM "Tasks" WHERE "Id" = $1""", forgedTask.Id));
        Assert.Equal("A's", (await a.GetProjectAsync(project.Id)).Name);
        Assert.Equal("A's", (await a.GetTaskAsync(task.Id)).Title);
    }

    // --- Relationships -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Linking_to_another_users_project_is_refused_exactly_like_linking_to_a_missing_one()
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, bId) = await _factory.NewUserAsync();
        var project = await a.CreateProjectAsync("A's private name");
        var mine = await b.CreateTaskAsync("B's task");

        var create = await b.PostAsync(TasksPath, new { title = "Sneaky", projectId = project.Id });
        var createMissing = await b.PostAsync(TasksPath, new { title = "Sneaky", projectId = Guid.NewGuid() });
        var update = await b.PutAsync($"{TasksPath}/{mine.Id}", new { title = "Sneaky", projectId = project.Id, version = mine.Version });
        var updateMissing = await b.PutAsync($"{TasksPath}/{mine.Id}", new { title = "Sneaky", projectId = Guid.NewGuid(), version = mine.Version });

        foreach (var (other, missing) in new[] { (create, createMissing), (update, updateMissing) })
        {
            Assert.Equal(["projectId"], (await other.ErrorsAsync()).Keys);
            Assert.Equal(await missing.NormalisedBodyAsync(), await other.NormalisedBodyAsync());
        }

        Assert.Equal(1L, await Sql.ScalarAsync("""SELECT count(*) FROM "Tasks" WHERE "OwnerId" = $1""", bId));
        Assert.Equal(mine, await b.GetTaskAsync(mine.Id));
    }

    [Fact]
    public async Task Filtering_by_another_users_project_is_an_empty_page_exactly_like_an_unknown_one()
    {
        var (a, _) = await _factory.NewUserAsync();
        var (b, _) = await _factory.NewUserAsync();
        var project = await a.CreateProjectAsync("A's private name");
        await a.CreateTaskAsync("A's task", project.Id);

        var other = await b.GetAsync($"{TasksPath}?projectId={project.Id}");
        var unknown = await b.GetAsync($"{TasksPath}?projectId={Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        var body = await other.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), body);
        Assert.DoesNotContain("private name", body);
    }

    [Fact]
    public async Task The_database_itself_refuses_a_task_that_names_another_owners_project()
    {
        var owner = await DataLayer.NewUserAsync();
        var intruder = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => DataLayer.TaskOfAsync(intruder, project));

        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "FK_Tasks_Projects_OwnerId_ProjectId"), (refused.SqlState, refused.ConstraintName));
        await DataLayer.TaskOfAsync(intruder, projectId: null);
        await DataLayer.TaskOfAsync(owner, project);
    }

    [Fact]
    public async Task The_database_refuses_to_delete_a_project_that_still_has_tasks()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => Sql.ExecuteAsync("""DELETE FROM "Projects" WHERE "Id" = $1""", project));

        // PostgreSQL 18 reports ON DELETE RESTRICT as a restrict violation, not as a foreign-key violation.
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
    }

    [Fact]
    public async Task Removing_a_user_removes_their_projects_and_tasks()
    {
        var owner = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(owner);
        await DataLayer.TaskOfAsync(owner, project);
        await DataLayer.TaskOfAsync(owner);

        await Sql.ExecuteAsync("""DELETE FROM "AspNetUsers" WHERE "Id" = $1""", owner);

        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "Projects" WHERE "OwnerId" = $1""", owner));
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "Tasks" WHERE "OwnerId" = $1""", owner));
    }
}
