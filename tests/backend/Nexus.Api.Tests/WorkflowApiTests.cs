using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Moves, the history they and edits leave, comments, keys and the project's key figures.</summary>
public sealed class WorkflowApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static string Offered(TaskDto task) => string.Join(' ', task.Moves.Select(m => $"{m.Move}>{m.To}"));

    // --- Moves ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_task_moves_through_the_workflow_and_each_response_offers_the_next_moves()
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Walk");
        Assert.Equal("start>inProgress block>blocked cancel>cancelled", Offered(task));
        Assert.Equal(("next", false), (task.Moves[0].Control, task.Moves[0].NeedsReason));
        Assert.Equal(("more", true), (task.Moves[1].Control, task.Moves[1].NeedsReason));

        task = await client.MoveTaskAsync(task.Id, "start");
        Assert.Equal(("inProgress", "complete>done return>toDo block>blocked cancel>cancelled"), (task.Status, Offered(task)));

        task = await client.MoveTaskAsync(task.Id, "block", "  Waiting for DNS  ");
        Assert.Equal(("blocked", "Waiting for DNS", "unblock>inProgress cancel>cancelled"), (task.Status, task.StatusReason, Offered(task)));

        task = await client.MoveTaskAsync(task.Id, "unblock");
        Assert.Equal(("inProgress", null), (task.Status, task.StatusReason));

        task = await client.MoveTaskAsync(task.Id, "complete");
        Assert.Equal(("done", "reopen>inProgress"), (task.Status, Offered(task)));
        Assert.Equal(task.UpdatedUtc, task.CompletedUtc);

        task = await client.MoveTaskAsync(task.Id, "reopen");
        Assert.Equal(("inProgress", null), (task.Status, task.CompletedUtc));

        task = await client.MoveTaskAsync(task.Id, "return");
        task = await client.MoveTaskAsync(task.Id, "cancel", "Not needed");
        Assert.Equal(("cancelled", "Not needed", "reopen>toDo"), (task.Status, task.StatusReason, Offered(task)));

        task = await client.MoveTaskAsync(task.Id, "reopen");
        Assert.Equal(("toDo", null), (task.Status, task.StatusReason));
    }

    [Theory]
    [InlineData("", "complete")]
    [InlineData("", "return")]
    [InlineData("", "reopen")]
    [InlineData("", "unblock")]
    [InlineData("start", "start")]
    [InlineData("start complete", "block")]
    [InlineData("start complete", "cancel")]
    [InlineData("cancel", "block")]
    [InlineData("cancel", "cancel")]
    [InlineData("block", "complete")]
    public async Task A_move_that_is_not_allowed_is_a_409_and_changes_nothing(string first, string move)
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Still");
        foreach (var step in first.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            task = await client.MoveTaskAsync(task.Id, step, "why");
        }

        var response = await client.PostAsync($"{TasksPath}/{task.Id}/moves", new { move, reason = "why" });

        var problem = await response.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
        Assert.Equal("move_not_allowed", problem.GetProperty("code").GetString());
        Assert.Equal(task, await client.GetTaskAsync(task.Id));
        Assert.DoesNotContain(await client.HistoryAsync(task.Id), h => h.Move == move && h.OccurredUtc > task.UpdatedUtc);
    }

    [Theory]
    [InlineData("block", null)]
    [InlineData("block", "   ")]
    [InlineData("cancel", null)]
    [InlineData("cancel", "")]
    public async Task Blocking_and_cancelling_need_a_typed_reason(string move, string? reason)
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Name");

        var response = await client.PostAsync($"{TasksPath}/{task.Id}/moves", new { move, reason });

        Assert.Equal(["reason"], (await response.ErrorsAsync()).Keys);
        Assert.Equal(task, await client.GetTaskAsync(task.Id));
    }

    [Theory]
    [InlineData("""{}""", "move")]
    [InlineData("""{"move":"finish"}""", "move")]
    [InlineData("""{"move":"Start"}""", "move")]
    [InlineData("""{"move":"1"}""", "move")]
    public async Task An_unknown_move_is_a_400(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Name");

        var response = await client.SendAsync(
            HttpMethod.Post, $"{TasksPath}/{task.Id}/moves", JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
    }

    // --- History ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Creation_every_edited_field_and_every_move_are_recorded_with_old_and_new_values()
    {
        var (client, _) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Website");
        var home = await client.CreateProjectAsync("Home");
        var task = await client.CreateTaskAsync("Old title", web.Id, 3, "2027-01-10", "Old text");

        var edited = await (await client.PutAsync($"{TasksPath}/{task.Id}", new
        {
            title = "New title",
            description = "New text",
            projectId = home.Id,
            priority = 1,
            startDate = "2027-01-05",
            dueDate = (string?)null,
            version = task.Version,
        })).ReadAsync<TaskDto>();
        await client.MoveTaskAsync(task.Id, "start");
        await client.MoveTaskAsync(task.Id, "block", "Waiting");
        // An update that changes nothing records nothing.
        var current = await client.GetTaskAsync(task.Id);
        await client.PutAsync($"{TasksPath}/{task.Id}", new
        {
            title = "New title",
            description = "New text",
            projectId = home.Id,
            priority = 1,
            startDate = "2027-01-05",
            version = current.Version,
        });

        var history = await client.HistoryAsync(task.Id);

        Assert.All(history, h => Assert.Equal((task.Id, edited.Key, "New title"), (h.TaskId, h.TaskKey, h.TaskTitle)));
        var created = history[^1];
        Assert.Equal(("created", "Old title", "Website", 3), (created.Kind, created.NewValue, created.ProjectName, created.Priority));
        var edits = history.Where(h => h.Kind == "edited").ToDictionary(h => h.Field!, h => (h.OldValue, h.NewValue));
        Assert.Equal(6, edits.Count);
        Assert.Equal(("Old title", "New title"), edits["title"]);
        Assert.Equal(("Old text", "New text"), edits["description"]);
        Assert.Equal(("3", "1"), edits["priority"]);
        Assert.Equal(((string?)null, "2027-01-05"), edits["startDate"]);
        Assert.Equal(("2027-01-10", (string?)null), edits["dueDate"]);
        Assert.Equal(("Website", "Home"), edits["project"]);
        Assert.Equal(
            [("block", "inProgress", "blocked", "Waiting"), ("start", "toDo", "inProgress", null)],
            history.Where(h => h.Kind == "moved").Select(h => (h.Move!, h.OldValue!, h.NewValue!, h.Reason)));
        Assert.Equal(9, history.Count);
        Assert.True(history.Zip(history.Skip(1)).All(pair => pair.First.OccurredUtc >= pair.Second.OccurredUtc));
    }

    [Fact]
    public async Task Deleting_a_project_records_that_its_tasks_left_it()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Doomed");
        var task = await client.CreateTaskAsync("Survivor", project.Id);

        await client.DeleteAsync($"{ProjectsPath}/{project.Id}");

        var latest = (await client.HistoryAsync(task.Id))[0];
        Assert.Equal(("edited", "project", "Doomed", null), (latest.Kind, latest.Field, latest.OldValue, latest.NewValue));
    }

    [Fact]
    public async Task History_is_paged_and_a_project_shows_the_changes_to_its_tasks()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Project");
        var task = await client.CreateTaskAsync("Inside", project.Id);
        await client.CreateTaskAsync("Outside");
        await client.MoveTaskAsync(task.Id, "start");

        var page = await (await client.GetAsync($"{TasksPath}/{task.Id}/history?page=2&pageSize=1")).ReadAsync<PageDto<HistoryDto>>();
        var activity = await (await client.GetAsync($"{ProjectsPath}/{project.Id}/activity?pageSize=5")).ReadAsync<PageDto<HistoryDto>>();

        Assert.Equal((2, "created"), (page.TotalCount, Assert.Single(page.Items).Kind));
        Assert.Equal(["moved", "created"], activity.Items.Select(h => h.Kind));
        Assert.All(activity.Items, h => Assert.Equal("Inside", h.TaskTitle));
        Assert.Equal(["pageSize"], (await (await client.GetAsync($"{TasksPath}/{task.Id}/history?pageSize=0")).ErrorsAsync()).Keys);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("POST")]
    public async Task There_is_no_way_to_write_history(string method)
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Name");

        var response = await client.SendAsync(new HttpMethod(method), $"{TasksPath}/{task.Id}/history", new { });

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    // --- Comments -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Comments_are_added_edited_and_deleted_without_touching_the_history_or_the_task()
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Talked about");
        var path = $"{TasksPath}/{task.Id}/comments";

        var added = await (await client.PostAsync(path, new { text = "  First\nthought  " })).ReadAsync<CommentDto>(HttpStatusCode.Created);
        await client.PostAsync(path, new { text = "Second" });
        Assert.Equal(("First\nthought", null), (added.Text, added.EditedUtc));

        var same = await (await client.PutAsync($"{path}/{added.Id}", new { text = "First\nthought", version = added.Version }))
            .ReadAsync<CommentDto>();
        Assert.Null(same.EditedUtc);
        var edited = await (await client.PutAsync($"{path}/{added.Id}", new { text = "Changed", version = added.Version }))
            .ReadAsync<CommentDto>();
        Assert.Equal(("Changed", added.CreatedUtc), (edited.Text, edited.CreatedUtc));
        Assert.True(edited.EditedUtc > edited.CreatedUtc);

        var stale = await client.PutAsync($"{path}/{added.Id}", new { text = "Mine", version = added.Version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var list = await (await client.GetAsync(path)).ReadAsync<PageDto<CommentDto>>();
        Assert.Equal(["Second", "Changed"], list.Items.Select(c => c.Text));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{path}/{added.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{path}/{added.Id}")).StatusCode);
        Assert.Single((await (await client.GetAsync(path)).ReadAsync<PageDto<CommentDto>>()).Items);
        Assert.Equal(["created"], (await client.HistoryAsync(task.Id)).Select(h => h.Kind));
        Assert.Equal(task, await client.GetTaskAsync(task.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0000")]
    public async Task A_comment_needs_text(string text)
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Name");

        var response = await client.PostAsync($"{TasksPath}/{task.Id}/comments", new { text });
        var tooLong = await client.PostAsync($"{TasksPath}/{task.Id}/comments", new { text = new string('a', 4001) });

        Assert.Equal(["text"], (await response.ErrorsAsync()).Keys);
        Assert.Equal(["text"], (await tooLong.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task The_combined_list_holds_comments_and_changes_newest_first_and_pages()
    {
        var (client, _) = await _factory.NewUserAsync();
        var task = await client.CreateTaskAsync("Mixed");
        await client.PostAsync($"{TasksPath}/{task.Id}/comments", new { text = "before starting" });
        await client.MoveTaskAsync(task.Id, "start");
        await client.PostAsync($"{TasksPath}/{task.Id}/comments", new { text = "after starting" });

        async Task<PageDto<FeedDto>> Feed(string query) =>
            await (await client.GetAsync($"{TasksPath}/{task.Id}/feed{query}")).ReadAsync<PageDto<FeedDto>>();

        var all = await Feed("");
        Assert.Equal(4, all.TotalCount);
        Assert.Equal(
            ["comment:after starting", "change:moved", "comment:before starting", "change:created"],
            all.Items.Select(i => $"{i.Type}:{i.Comment?.Text ?? i.Change!.Kind}"));
        var second = await Feed("?page=2&pageSize=3");
        Assert.Equal(["created"], second.Items.Select(i => i.Change!.Kind));
    }

    // --- Keys -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_prefix_counts_on_its_own_and_tasks_without_a_project_use_TASK()
    {
        var (client, _) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Website relaunch");
        var home = await client.CreateProjectAsync("Home admin");

        Assert.Equal("WEB", web.KeyPrefix);
        Assert.Equal("WEB-1", (await client.CreateTaskAsync("a", web.Id)).Key);
        Assert.Equal("HOM-1", (await client.CreateTaskAsync("b", home.Id)).Key);
        Assert.Equal("TASK-1", (await client.CreateTaskAsync("c")).Key);
        Assert.Equal("WEB-2", (await client.CreateTaskAsync("d", web.Id)).Key);
        Assert.Equal("TASK-2", (await client.CreateTaskAsync("e")).Key);

        // Another user has their own numbers and prefixes.
        var (other, _) = await _factory.NewUserAsync();
        Assert.Equal("WEB", (await other.CreateProjectAsync("Website")).KeyPrefix);
        Assert.Equal("TASK-1", (await other.CreateTaskAsync("x")).Key);
    }

    [Fact]
    public async Task Tasks_created_at_the_same_time_get_different_numbers()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Busy");
        await client.EnsureTokenAsync();

        var filed = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => client.CreateTaskAsync($"p{i}", project.Id)));
        var loose = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => client.CreateTaskAsync($"t{i}")));

        Assert.Equal(Enumerable.Range(1, 8), filed.Select(t => int.Parse(t.Key.Split('-')[1])).Order());
        Assert.Equal(Enumerable.Range(1, 8), loose.Select(t => int.Parse(t.Key.Split('-')[1])).Order());
    }

    [Fact]
    public async Task A_prefix_is_unique_for_its_owner_and_is_never_reused()
    {
        var (client, _) = await _factory.NewUserAsync();
        var first = await client.CreateProjectAsync("Website", keyPrefix: " web ");
        Assert.Equal("WEB", first.KeyPrefix);

        var taken = await client.PostAsync(ProjectsPath, new { name = "Website two", keyPrefix = "WEB" });
        var errors = await taken.ErrorsAsync();
        Assert.Equal("That prefix is already used. Choose another, for example WT.", errors["keyPrefix"][0]);
        Assert.Equal(["keyPrefix"], (await (await client.PostAsync(ProjectsPath, new { name = "n", keyPrefix = "TASK" })).ErrorsAsync()).Keys);
        Assert.Equal(["keyPrefix"], (await (await client.PostAsync(ProjectsPath, new { name = "n", keyPrefix = "1!" })).ErrorsAsync()).Keys);

        // With no prefix given, a free one is chosen.
        Assert.Equal("WT", (await client.CreateProjectAsync("Website two")).KeyPrefix);

        await client.DeleteAsync($"{ProjectsPath}/{first.Id}");
        Assert.Equal(["keyPrefix"], (await (await client.PostAsync(ProjectsPath, new { name = "n", keyPrefix = "WEB" })).ErrorsAsync()).Keys);
        var suggestion = await (await client.GetAsync($"{ProjectsPath}/key-suggestion?name=Website")).ReadAsync<JsonElement>();
        Assert.Equal("WEB2", suggestion.GetProperty("prefix").GetString());
    }

    [Fact]
    public async Task A_prefix_can_change_until_a_task_has_a_key_with_it()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Website");
        Assert.False(project.KeyPrefixLocked);

        var changed = await (await client.PutAsync(
            $"{ProjectsPath}/{project.Id}", new { name = "Website", keyPrefix = "SITE", version = project.Version })).ReadAsync<ProjectDto>();
        Assert.Equal("SITE", changed.KeyPrefix);
        // The old one was never used, so it is free again.
        Assert.Equal("WEB", (await client.CreateProjectAsync("Web")).KeyPrefix);

        var task = await client.CreateTaskAsync("first", project.Id);
        Assert.Equal("SITE-1", task.Key);
        var locked = await client.GetProjectAsync(project.Id);
        Assert.True(locked.KeyPrefixLocked);
        var refused = await client.PutAsync(
            $"{ProjectsPath}/{project.Id}", new { name = "Website", keyPrefix = "OTHER", version = locked.Version });
        Assert.Equal(["keyPrefix"], (await refused.ErrorsAsync()).Keys);

        // Leaving the prefix out keeps it, and deleting the task does not unlock it.
        await client.DeleteAsync($"{TasksPath}/{task.Id}");
        var renamed = await (await client.PutAsync(
            $"{ProjectsPath}/{project.Id}", new { name = "Renamed", version = locked.Version })).ReadAsync<ProjectDto>();
        Assert.Equal(("SITE", true), (renamed.KeyPrefix, renamed.KeyPrefixLocked));
    }

    // --- Project figures ------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_project_read_with_today_has_its_key_figures_and_status_counts()
    {
        var (client, _) = await _factory.NewUserAsync();
        var today = DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime);
        string Day(int offset) => today.AddDays(offset).ToString("yyyy-MM-dd");
        var project = await (await client.PostAsync(ProjectsPath, new { name = "Measured", targetDate = "2030-06-30" }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        Assert.Equal(new DateOnly(2030, 6, 30), project.TargetDate);
        await client.CompleteTaskAsync((await client.CreateTaskAsync("done", project.Id)).Id);
        await client.CreateTaskAsync("late", project.Id, 1, Day(-4));
        await client.CreateTaskAsync("soon", project.Id, 2, Day(3));
        await client.MoveTaskAsync((await client.CreateTaskAsync("dropped", project.Id, 1, Day(-9))).Id, "cancel", "why");

        var read = await (await client.GetAsync($"{ProjectsPath}/{project.Id}?today={Day(0)}")).ReadAsync<ProjectDto>();

        Assert.Equal(
            [("progress", "percent", 33, "1 of 3 tasks done"), ("overdue", "count", 1, "Oldest 4 days late"), ("dueSoon", "count", 1, "1 at P1 or P2")],
            read.Kpis!.Select(k => (k.Key, k.Format, k.Value, k.Detail!)));
        Assert.Equal(new CountsDto(2, 0, 0, 1, 1), read.StatusCounts);
        Assert.Equal(new ProgressDto(3, 1, 33), read.Progress);
        Assert.Null((await client.GetProjectAsync(project.Id)).Kpis);
        Assert.Equal(["today"], (await (await client.GetAsync($"{ProjectsPath}/{project.Id}?today=2001-01-01")).ErrorsAsync()).Keys);
        Assert.Equal(["today"], (await (await client.GetAsync($"{ProjectsPath}/{project.Id}?today=soon")).ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task A_move_is_not_logged_with_its_reason_and_a_comment_is_not_logged_at_all()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services => services.AddLogging(builder => builder.AddProvider(logs)),
        };
        var (client, _) = await factory.NewUserAsync();
        var task = await client.CreateTaskAsync("zebra-title");

        await client.MoveTaskAsync(task.Id, "block", "zebra-reason");
        await client.PostAsync($"{TasksPath}/{task.Id}/comments", new { text = "zebra-comment" });
        await client.GetAsync($"{ProjectsPath}/key-suggestion?name=zebra-name");

        var text = string.Join('\n', logs.Entries.Select(e =>
            $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));
        Assert.Contains($"Task {task.Id} moved.", text);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
    }
}
