using System.Net;
using System.Text.Json;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>The narrow changes of a task's due date and a project's target date that a drag on the calendar makes.</summary>
public sealed class DateMoveApiTests : IAsyncDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Moving_a_due_date_changes_nothing_else_and_is_recorded()
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Send invoice", dueDate: "2027-06-23", description: "Kept", priority: 2, startDate: "2027-06-01");
        var path = $"{TasksPath}/{task.Id}/due-date";

        var moved = await (await client.PostAsync(path, new { dueDate = "2027-06-25", version = task.Version })).ReadAsync<TaskDto>();

        Assert.Equal(new DateOnly(2027, 6, 25), moved.DueDate);
        Assert.Equal((task.Title, task.Description, task.Priority, task.StartDate), (moved.Title, moved.Description, moved.Priority, moved.StartDate));
        var change = Assert.Single(await client.HistoryAsync(task.Id), h => h.Field == "dueDate");
        Assert.Equal(("2027-06-23", "2027-06-25"), (change.OldValue, change.NewValue));

        var stale = await client.PostAsync(path, new { dueDate = "2027-06-30", version = task.Version });
        Assert.Equal("concurrency_conflict", (await stale.ReadAsync<JsonElement>(HttpStatusCode.Conflict)).GetProperty("code").GetString());

        var early = await (await client.PostAsync(path, new { dueDate = "2027-05-31", version = moved.Version })).ErrorsAsync();
        Assert.Equal(["The due date must be on or after the start date."], early["dueDate"]);
        Assert.Equal(["dueDate"], (await (await client.PostAsync(path, new { version = moved.Version })).ErrorsAsync()).Keys);
        Assert.Equal(["dueDate"], (await (await client.PostAsync(path, new { dueDate = "2101-01-01", version = moved.Version })).ErrorsAsync()).Keys);
        Assert.Equal(["version"], (await (await client.PostAsync(path, new { dueDate = "2027-06-26" })).ErrorsAsync()).Keys);
        Assert.Equal(moved, await client.GetTaskAsync(task.Id));
    }

    [Fact]
    public async Task Moving_a_target_date_changes_nothing_else()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await (await client.PostAsync(ProjectsPath, new { name = "Website", description = "Kept", targetDate = "2027-06-23" }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        var path = $"{ProjectsPath}/{project.Id}/target-date";

        var moved = await (await client.PostAsync(path, new { targetDate = "2027-07-01", version = project.Version }))
            .ReadAsync<ProjectDto>();

        Assert.Equal(new DateOnly(2027, 7, 1), moved.TargetDate);
        Assert.Equal((project.Name, project.Description, project.KeyPrefix, project.Status), (moved.Name, moved.Description, moved.KeyPrefix, moved.Status));

        var stale = await client.PostAsync(path, new { targetDate = "2027-07-02", version = project.Version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(["targetDate"], (await (await client.PostAsync(path, new { version = moved.Version })).ErrorsAsync()).Keys);
        Assert.Equal(["targetDate"], (await (await client.PostAsync(path, new { targetDate = "23/06/2027", version = moved.Version })).ErrorsAsync()).Keys);
    }
}
