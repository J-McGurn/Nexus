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
            status = "done",
            key = "ZZZ-99",
            keyNumber = 99,
            completedUtc = "2001-01-01T00:00:00Z",
        });
        var task = await response.ReadAsync<TaskDto>(HttpStatusCode.Created);

        Assert.Equal($"{TasksPath}/{task.Id}", response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.NotEqual(chosen, task.Id);
        Assert.Equal(("TASK-1", "Write the brief", "toDo", 3), (task.Key, task.Title, task.Status, task.Priority));
        Assert.Null(task.Description);
        Assert.Null(task.DueDate);
        Assert.Null(task.StartDate);
        Assert.Null(task.ProjectId);
        Assert.Null(task.CompletedUtc);
        Assert.Null(task.StatusReason);
        Assert.Equal(userId, await Sql.ScalarAsync("""SELECT "OwnerId" FROM "Tasks" WHERE "Id" = $1""", task.Id));
        Assert.Equal(task, await client.GetTaskAsync(task.Id));
    }

    [Fact]
    public async Task Every_field_round_trips_including_the_project_name_and_date_only_dates()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Kitchen");

        var task = await client.CreateTaskAsync("Order tiles", project.Id, 1, "2028-02-29", "Line one\nLine two", "2028-02-01");
        var json = await (await client.GetAsync($"{TasksPath}/{task.Id}")).ReadAsync<JsonElement>();

        Assert.Equal((1, new DateOnly(2028, 2, 29), new DateOnly(2028, 2, 1), "Kitchen", "KIT-1"),
            (task.Priority, task.DueDate!.Value, task.StartDate!.Value, task.ProjectName, task.Key));
        Assert.Equal("2028-02-29", json.GetProperty("dueDate").GetString());
        Assert.Equal(1, json.GetProperty("priority").GetInt32());
        Assert.Equal("Line one\nLine two", task.Description);
    }

    [Theory]
    [InlineData("""{}""", "title")]
    [InlineData("""{"title":" "}""", "title")]
    [InlineData("""{"title":"a\u0000"}""", "title")]
    [InlineData("""{"title":"t","priority":0}""", "priority")]
    [InlineData("""{"title":"t","priority":6}""", "priority")]
    [InlineData("""{"title":"t","dueDate":"2026-02-30"}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":"tomorrow"}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":""}""", "dueDate")]
    [InlineData("""{"title":"t","dueDate":"2101-01-01"}""", "dueDate")]
    [InlineData("""{"title":"t","startDate":"1999-12-31"}""", "startDate")]
    [InlineData("""{"title":"t","startDate":"2027-01-02","dueDate":"2027-01-01"}""", "startDate")]
    [InlineData("""{"title":"t","projectId":"abc"}""", "projectId")]
    [InlineData("""{"title":"t","projectId":""}""", "projectId")]
    [InlineData("""{"title":"t","projectId":"00000000-0000-0000-0000-000000000000"}""", "projectId")]
    public async Task An_invalid_value_is_a_400_keyed_by_the_field_and_uses_no_key(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.SendAsync(HttpMethod.Post, TasksPath, JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
        Assert.Equal(0, (await client.ListTasksAsync()).TotalCount);
        Assert.Equal("TASK-1", (await client.CreateTaskAsync("next")).Key);
    }

    [Fact]
    public async Task A_priority_that_is_not_a_number_is_a_400()
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.PostAsync(TasksPath, new { title = "t", priority = "high" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Put_replaces_every_field_and_an_omitted_optional_field_is_cleared_or_defaulted()
    {
        var (client, _) = await _factory.NewUserAsync();
        var first = await client.CreateProjectAsync("First");
        var second = await client.CreateProjectAsync("Second");
        var created = await client.CreateTaskAsync("Before", first.Id, 4, "2027-03-01", "Text", "2027-02-01");

        var moved = await (await client.PutAsync($"{TasksPath}/{created.Id}", new
        {
            title = "After",
            description = "New",
            projectId = second.Id,
            priority = 2,
            dueDate = "2027-04-01",
            startDate = "2027-03-15",
            version = created.Version,
        })).ReadAsync<TaskDto>();
        Assert.Equal(("After", "New", "Second", 2, new DateOnly(2027, 4, 1), new DateOnly(2027, 3, 15)),
            (moved.Title, moved.Description, moved.ProjectName, moved.Priority, moved.DueDate!.Value, moved.StartDate!.Value));
        // The key names where the task was created, and never changes.
        Assert.Equal(("FIR-1", "FIR-1"), (created.Key, moved.Key));
        Assert.NotEqual(created.Version, moved.Version);

        var cleared = await (await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "After", version = moved.Version }))
            .ReadAsync<TaskDto>();
        Assert.Equal((null, null, 3, (DateOnly?)null, (DateOnly?)null),
            (cleared.Description, cleared.ProjectId, cleared.Priority, cleared.DueDate, cleared.StartDate));
        Assert.Equal("FIR-1", cleared.Key);
    }

    [Fact]
    public async Task A_stale_version_is_409_and_changes_nothing()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateTaskAsync("Name");
        var started = await client.MoveTaskAsync(created.Id, "start");

        var response = await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "Mine", version = created.Version });

        var problem = await response.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
        Assert.Equal("concurrency_conflict", problem.GetProperty("code").GetString());
        Assert.Equal(started, await client.GetTaskAsync(created.Id));
    }

    [Fact]
    public async Task The_list_filters_by_status_and_project()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Project");
        await client.CreateTaskAsync("todo");
        await client.MoveTaskAsync((await client.CreateTaskAsync("doing", project.Id)).Id, "start");
        await client.MoveTaskAsync((await client.CreateTaskAsync("blocked", project.Id)).Id, "block", "why");
        await client.CompleteTaskAsync((await client.CreateTaskAsync("done", project.Id)).Id);
        await client.MoveTaskAsync((await client.CreateTaskAsync("cancelled")).Id, "cancel", "why");

        async Task<string> Titles(string query) =>
            string.Join(',', (await client.ListTasksAsync(query)).Items.Select(t => t.Title).Order(StringComparer.Ordinal));

        Assert.Equal("blocked,cancelled,doing,done,todo", await Titles(""));
        Assert.Equal("blocked,cancelled,doing,done,todo", await Titles("?status=all"));
        Assert.Equal("blocked,doing,todo", await Titles("?status=open"));
        Assert.Equal("todo", await Titles("?status=toDo"));
        Assert.Equal("doing", await Titles("?status=inProgress"));
        Assert.Equal("blocked", await Titles("?status=blocked"));
        Assert.Equal("done", await Titles("?status=done"));
        Assert.Equal("cancelled", await Titles("?status=cancelled"));
        Assert.Equal("cancelled,done", await Titles("?status=done,cancelled"));
        Assert.Equal("blocked,doing,done", await Titles($"?projectId={project.Id}"));
        Assert.Equal("blocked,doing", await Titles($"?projectId={project.Id}&status=open"));
        Assert.Equal("cancelled,todo", await Titles("?projectId=none"));
        Assert.Equal("", await Titles($"?projectId={Guid.NewGuid()}"));
    }

    [Theory]
    [InlineData("?status=completed", "status")]
    [InlineData("?status=toDo,nope", "status")]
    [InlineData("?projectId=abc", "projectId")]
    [InlineData("?projectId=", "projectId")]
    [InlineData("?priority=0", "priority")]
    [InlineData("?priority=high", "priority")]
    [InlineData("?due=soon", "due")]
    [InlineData("?today=yesterday", "today")]
    [InlineData("?sort=name", "sort")]
    [InlineData("?sort=default1", "sort")]
    [InlineData("?direction=DESC", "direction")]
    [InlineData("?page=0", "page")]
    [InlineData("?pageSize=201", "pageSize")]
    [InlineData("?due=today", "today")]
    [InlineData("?due=overdue", "today")]
    [InlineData("?due=upcoming", "today")]
    [InlineData("?due=attention", "today")]
    [InlineData("?due=today&today=2001-01-01", "today")]
    public async Task A_bad_query_value_is_a_400_on_that_field(string query, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{TasksPath}{query}");

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Deleting_answers_204_and_afterwards_the_task_is_404_on_every_route_and_its_records_are_gone()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateTaskAsync("Name");
        await client.PostAsync($"{TasksPath}/{created.Id}/comments", new { text = "note" });

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{TasksPath}/{created.Id}")).StatusCode);

        foreach (var path in new[] { "", "/history", "/feed", "/comments" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{TasksPath}/{created.Id}{path}")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{TasksPath}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync($"{TasksPath}/{created.Id}/moves", new { move = "start" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync($"{TasksPath}/{created.Id}/comments", new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsync($"{TasksPath}/{created.Id}", new { title = "x", version = "1" })).StatusCode);
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "TaskHistory" WHERE "TaskId" = $1""", created.Id));
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "TaskComments" WHERE "TaskId" = $1""", created.Id));
        // A number is never reused.
        Assert.Equal("TASK-2", (await client.CreateTaskAsync("next")).Key);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("GET", "/{id}")]
    [InlineData("PUT", "/{id}")]
    [InlineData("DELETE", "/{id}")]
    [InlineData("POST", "/{id}/moves")]
    [InlineData("GET", "/{id}/history")]
    [InlineData("GET", "/{id}/feed")]
    [InlineData("GET", "/{id}/comments")]
    [InlineData("POST", "/{id}/comments")]
    [InlineData("PUT", "/{id}/comments/{id}")]
    [InlineData("DELETE", "/{id}/comments/{id}")]
    public async Task Every_route_needs_a_session(string method, string path)
    {
        using var client = _factory.CreateTestClient();

        var response = await client.SendAsync(
            new HttpMethod(method), TasksPath + path.Replace("{id}", Guid.NewGuid().ToString()), method is "POST" or "PUT" ? new { } : null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
