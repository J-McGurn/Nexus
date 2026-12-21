using System.Net;
using System.Text.Json;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>The task endpoints over real HTTP and a real database.</summary>
public sealed class TaskApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Creating_returns_201_with_defaults_and_ignores_properties_that_are_not_editable()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var chosen = Guid.NewGuid();

        var response = await client.PostAsync(TasksPath, new
        {
            title = "  Write the brief ",
            id = chosen,
            ownerId = Guid.NewGuid(),
            status = "completed",
            completedUtc = "2001-01-01T00:00:00Z",
        });
        var task = await response.ReadAsync<TaskDto>(HttpStatusCode.Created);

        Assert.Equal($"{TasksPath}/{task.Id}", response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.NotEqual(chosen, task.Id);
        Assert.Equal(("Write the brief", "open", "none"), (task.Title, task.Status, task.Priority));
        Assert.Null(task.Description);
        Assert.Null(task.DueDate);
        Assert.Null(task.ProjectId);
        Assert.Null(task.ProjectName);
        Assert.Null(task.CompletedUtc);
        Assert.Equal(userId, await Sql.ScalarAsync("""SELECT "OwnerId" FROM "Tasks" WHERE "Id" = $1""", task.Id));
        Assert.Equal(task, await client.GetTaskAsync(task.Id));
    }

    [Fact]
    public async Task Every_field_round_trips_including_the_project_name_and_a_date_only_due_date()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Kitchen");

        var task = await client.CreateTaskAsync("Order tiles", project.Id, "high", "2028-02-29", "Line one\nLine two");
        var json = await (await client.GetAsync($"{TasksPath}/{task.Id}")).ReadAsync<JsonElement>();

        Assert.Equal(("high", new DateOnly(2028, 2, 29), "Kitchen"), (task.Priority, task.DueDate!.Value, task.ProjectName));
        Assert.Equal("2028-02-29", json.GetProperty("dueDate").GetString());
        Assert.Equal("Line one\nLine two", task.Description);
    }

    [Theory]
    [InlineData("""{}""", "title")]
    [InlineData("""{"title":" "}""", "title")]
    [InlineData("""{"title":"a\u0000"}""", "title")]
    [InlineData("""{"title":"t","priority":"urgent"}""", "priority")]
    [InlineData("""{"title":"t","priority":"High"}""", "priority")]
    [InlineData("""{"title":"t","priority":"3"}""", "priority")]
    [InlineData("""{"title":"t","dueDate":"2026-02-30"}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":"tomorrow"}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":""}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":"1999-12-31"}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":"2101-01-01"}""", "dueDate")]
    [InlineData("""{"title":"t","projectId":"abc"}""", "projectId")]
    [InlineData("""{"title":"t","projectId":""}""", "projectId")]
    [InlineData("""{"title":"t","projectId":"00000000-0000-0000-0000-000000000000"}""", "projectId")]
    public async Task An_invalid_value_is_a_400_keyed_by_the_field(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.SendAsync(HttpMethod.Post, TasksPath, JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
        Assert.Equal(0, (await client.ListTasksAsync()).TotalCount);
    }

    [Fact]
    public async Task Lengths_are_enforced_at_the_boundary_and_all_problems_come_in_one_answer()
    {
        var (client, _) = await _factory.NewUserAsync();

        await client.CreateTaskAsync(new string('t', 200), description: new string('d', 4000));
        var response = await client.PostAsync(TasksPath, new
        {
            title = new string('t', 201),
            description = new string('d', 4001),
            priority = "x",
            dueDate = "x",
            projectId = "x",
        });

        Assert.Equal(["description", "dueDate", "priority", "projectId", "title"],
            (await response.ErrorsAsync()).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Put_replaces_every_field_and_an_omitted_optional_field_is_cleared()
    {
        var (client, _) = await _factory.NewUserAsync();
        var first = await client.CreateProjectAsync("First");
        var second = await client.CreateProjectAsync("Second");
        var created = await client.CreateTaskAsync("Before", first.Id, "low", "2027-03-01", "Text");

        var moved = await (await client.PutAsync($"{TasksPath}/{created.Id}", new
        {
            title = "After",
            description = "New",
            projectId = second.Id,
            priority = "medium",
            dueDate = "2027-04-01",
            version = created.Version,
        })).ReadAsync<TaskDto>();
        Assert.Equal(("After", "New", "Second", "medium", new DateOnly(2027, 4, 1)),
            (moved.Title, moved.Description, moved.ProjectName, moved.Priority, moved.DueDate!.Value));
        Assert.NotEqual(created.Version, moved.Version);

        var cleared = await (await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "After", version = moved.Version }))
            .ReadAsync<TaskDto>();
        Assert.Equal((null, null, "none", (DateOnly?)null), (cleared.Description, cleared.ProjectId, cleared.Priority, cleared.DueDate));
    }

    [Fact]
    public async Task A_stale_version_is_409_and_changes_nothing()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateTaskAsync("Name");
        var completed = await client.CompleteTaskAsync(created.Id);

        var response = await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "Mine", version = created.Version });

        var problem = await response.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
        Assert.Equal("concurrency_conflict", problem.GetProperty("code").GetString());
        Assert.Equal(completed, await client.GetTaskAsync(created.Id));
    }

    [Fact]
    public async Task Complete_and_reopen_are_idempotent_need_no_version_and_keep_the_completion_time()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateTaskAsync("Name");

        async Task<TaskDto> Act(string action) =>
            await (await client.PostAsync($"{TasksPath}/{created.Id}/{action}")).ReadAsync<TaskDto>();

        Assert.Equal(created, await Act("reopen"));
        var completed = await Act("complete");
        Assert.Equal("completed", completed.Status);
        Assert.Equal(completed.UpdatedUtc, completed.CompletedUtc);
        Assert.Equal(completed, await Act("complete"));

        var reopened = await Act("reopen");
        Assert.Equal(("open", null), (reopened.Status, reopened.CompletedUtc));
        Assert.NotEqual(created.Version, reopened.Version);
    }

    [Fact]
    public async Task A_task_of_an_archived_project_stays_fully_manageable_and_a_task_can_be_linked_to_one()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Shelved");
        var existing = await client.CreateTaskAsync("Existing", project.Id);
        await client.PostAsync($"{ProjectsPath}/{project.Id}/archive");

        var added = await client.CreateTaskAsync("Added later", project.Id);
        Assert.Equal("completed", (await client.CompleteTaskAsync(existing.Id)).Status);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"{TasksPath}/{existing.Id}/reopen")).StatusCode);
        Assert.Equal(2, (await client.ListTasksAsync($"?projectId={project.Id}")).TotalCount);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PutAsync($"{TasksPath}/{added.Id}", new { title = "Renamed", projectId = project.Id, version = added.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{TasksPath}/{added.Id}")).StatusCode);
    }

    [Fact]
    public async Task The_list_filters_by_status_and_project_and_shows_all_statuses_newest_first_by_default()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Project");
        var loose = await client.CreateTaskAsync("Loose");
        var linked = await client.CreateTaskAsync("Linked", project.Id);
        var done = await client.CreateTaskAsync("Done", project.Id);
        await client.CompleteTaskAsync(done.Id);

        async Task<Guid[]> Ids(string query) => [.. (await client.ListTasksAsync(query)).Items.Select(t => t.Id)];

        Assert.Equal([done.Id, linked.Id, loose.Id], await Ids(""));
        Assert.Equal([done.Id, linked.Id, loose.Id], await Ids("?status=all"));
        Assert.Equal([linked.Id, loose.Id], await Ids("?status=open"));
        Assert.Equal([done.Id], await Ids("?status=completed"));
        Assert.Equal([done.Id, linked.Id], await Ids($"?projectId={project.Id}"));
        Assert.Equal([linked.Id], await Ids($"?projectId={project.Id}&status=open"));
        Assert.Equal([loose.Id], await Ids("?projectId=none"));
        Assert.Empty(await Ids($"?projectId={Guid.NewGuid()}"));
    }

    [Theory]
    [InlineData("?status=done", "status")]
    [InlineData("?projectId=abc", "projectId")]
    [InlineData("?projectId=", "projectId")]
    [InlineData("?priority=urgent", "priority")]
    [InlineData("?due=soon", "due")]
    [InlineData("?today=yesterday", "today")]
    [InlineData("?sort=name", "sort")]
    [InlineData("?direction=DESC", "direction")]
    [InlineData("?page=0", "page")]
    [InlineData("?pageSize=201", "pageSize")]
    [InlineData("?due=today", "today")]
    [InlineData("?due=overdue", "today")]
    [InlineData("?due=upcoming", "today")]
    [InlineData("?due=today&today=2001-01-01", "today")]
    public async Task A_bad_query_value_is_a_400_on_that_field(string query, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{TasksPath}{query}");

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Deleting_answers_204_and_afterwards_the_task_is_404_on_every_route()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateTaskAsync("Name");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{TasksPath}/{created.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{TasksPath}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{TasksPath}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{TasksPath}/{created.Id}/complete")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{TasksPath}/{created.Id}/reopen")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "x", version = "1" })).StatusCode);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("GET", "/{id}")]
    [InlineData("PUT", "/{id}")]
    [InlineData("DELETE", "/{id}")]
    [InlineData("POST", "/{id}/complete")]
    [InlineData("POST", "/{id}/reopen")]
    public async Task Every_route_needs_a_session(string method, string path)
    {
        using var client = _factory.CreateTestClient();

        var response = await client.SendAsync(
            new HttpMethod(method), TasksPath + path.Replace("{id}", Guid.NewGuid().ToString()), method is "POST" or "PUT" ? new { } : null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
