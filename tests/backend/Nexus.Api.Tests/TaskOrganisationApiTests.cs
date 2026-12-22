using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Priority, due windows, search, the default order, sorting and paging of the task list.</summary>
public sealed class TaskOrganisationApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd");

    private DateOnly ServerToday => DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime);

    private static async Task<string[]> TitlesAsync(TestClient client, string query) =>
        [.. (await client.ListTasksAsync(query)).Items.Select(t => t.Title)];

    [Fact]
    public async Task Priority_filters_the_list()
    {
        var (client, _) = await _factory.NewUserAsync();
        for (var priority = 1; priority <= 5; priority++)
        {
            await client.CreateTaskAsync($"P{priority}", priority: priority);
        }

        for (var priority = 1; priority <= 5; priority++)
        {
            Assert.Equal([$"P{priority}"], await TitlesAsync(client, $"?priority={priority}"));
        }
    }

    [Fact]
    public async Task Each_due_window_is_relative_to_the_date_the_client_gives_as_today()
    {
        var (client, _) = await _factory.NewUserAsync();
        var today = ServerToday;
        await client.CreateTaskAsync("due", dueDate: Day(today));
        await client.CreateTaskAsync("undated");
        var done = await client.CreateTaskAsync("done", dueDate: Day(today));
        await client.CompleteTaskAsync(done.Id);

        // The three boundaries: today is the day before, the due date itself, and the day after.
        Assert.Equal(["due"], await TitlesAsync(client, $"?status=open&due=upcoming&today={Day(today.AddDays(-1))}"));
        Assert.Empty(await TitlesAsync(client, $"?due=today&today={Day(today.AddDays(-1))}"));
        Assert.Empty(await TitlesAsync(client, $"?due=overdue&today={Day(today.AddDays(-1))}"));

        Assert.Empty(await TitlesAsync(client, $"?due=upcoming&today={Day(today)}"));
        Assert.Equal(["due"], await TitlesAsync(client, $"?status=open&due=today&today={Day(today)}"));
        Assert.Empty(await TitlesAsync(client, $"?due=overdue&today={Day(today)}"));

        Assert.Empty(await TitlesAsync(client, $"?due=upcoming&today={Day(today.AddDays(1))}"));
        Assert.Empty(await TitlesAsync(client, $"?due=today&today={Day(today.AddDays(1))}"));
        // A finished task is never overdue, whatever its date.
        Assert.Equal(["due"], await TitlesAsync(client, $"?due=overdue&today={Day(today.AddDays(1))}"));

        Assert.Equal(["done", "due"], (await TitlesAsync(client, $"?due=today&today={Day(today)}")).Order());
        Assert.Equal(["undated"], await TitlesAsync(client, "?due=none"));
    }

    [Fact]
    public async Task The_attention_window_is_open_tasks_overdue_or_due_within_seven_days()
    {
        var (client, _) = await _factory.NewUserAsync();
        var today = ServerToday;
        await client.CreateTaskAsync("late", dueDate: Day(today.AddDays(-30)));
        await client.CreateTaskAsync("sixth day", dueDate: Day(today.AddDays(6)));
        await client.CreateTaskAsync("seventh day", dueDate: Day(today.AddDays(7)));
        await client.CreateTaskAsync("undated");
        await client.CompleteTaskAsync((await client.CreateTaskAsync("finished", dueDate: Day(today))).Id);
        await client.MoveTaskAsync((await client.CreateTaskAsync("dropped", dueDate: Day(today))).Id, "cancel", "why");
        await client.MoveTaskAsync((await client.CreateTaskAsync("stuck", priority: 1, dueDate: Day(today))).Id, "block", "why");

        Assert.Equal(["stuck", "late", "sixth day"], await TitlesAsync(client, $"?due=attention&today={Day(today)}"));
    }

    [Theory]
    [InlineData(-2, true)]
    [InlineData(2, true)]
    [InlineData(-3, false)]
    [InlineData(3, false)]
    public async Task An_implausible_today_is_refused(int offset, bool accepted)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{TasksPath}?due=today&today={Day(ServerToday.AddDays(offset))}");

        if (accepted)
        {
            await response.ReadAsync<PageDto<TaskDto>>();
        }
        else
        {
            Assert.Equal(["today"], (await response.ErrorsAsync()).Keys);
        }
    }

    [Theory]
    [InlineData("alpha", "Alpha report")]
    [InlineData("  REPORT  ", "Alpha report")]
    [InlineData("50%", "50% done")]
    [InlineData("a_c", "a_c")]
    [InlineData("x\\y", "x\\y")]
    [InlineData("é", "Éclair")]
    public async Task Search_matches_part_of_the_title_ignoring_case_and_takes_wildcards_literally(string search, string expected)
    {
        var (client, _) = await _factory.NewUserAsync();
        foreach (var title in new[] { "Alpha report", "50% done", "500 done", "a_c", "abc", "x\\y", "xy", "Éclair", "Eclair" })
        {
            await client.CreateTaskAsync(title);
        }

        Assert.Equal([expected], await TitlesAsync(client, $"?q={Uri.EscapeDataString(search)}"));
    }

    [Fact]
    public async Task Search_also_matches_the_key_but_not_the_description_and_has_a_length_limit()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Website relaunch");
        await client.CreateTaskAsync("first", project.Id, description: "needle");
        await client.CreateTaskAsync("second", project.Id);
        await client.CreateTaskAsync("loose");

        Assert.Empty(await TitlesAsync(client, "?q=needle"));
        Assert.Equal(["second"], await TitlesAsync(client, "?q=web-2"));
        Assert.Equal(["first", "second"], await TitlesAsync(client, "?q=WEB-"));
        Assert.Equal(["loose"], await TitlesAsync(client, "?q=task-1"));
        Assert.Equal(3, (await TitlesAsync(client, "?q=%20")).Length);
        Assert.Empty(await TitlesAsync(client, $"?q={new string('a', 100)}"));
        Assert.Equal(["q"], (await (await client.GetAsync($"{TasksPath}?q={new string('a', 101)}")).ErrorsAsync()).Keys);
        Assert.Equal(["q"], (await (await client.GetAsync($"{TasksPath}?q=a%00b")).ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task The_default_order_is_priority_then_due_date_then_the_key_in_natural_order()
    {
        var (client, _) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Web", keyPrefix: "WEB");
        var home = await client.CreateProjectAsync("Home", keyPrefix: "HOME");
        var today = ServerToday;

        // Keys WEB-1 to WEB-11, all equal in priority and date, to show that 3 comes before 11.
        for (var i = 1; i <= 11; i++)
        {
            await client.CreateTaskAsync($"w{i}", web.Id);
        }

        await client.CreateTaskAsync("h1", home.Id);
        await client.CreateTaskAsync("urgent undated", web.Id, 1);
        await client.CreateTaskAsync("urgent later", web.Id, 1, Day(today.AddDays(9)));
        await client.CreateTaskAsync("urgent sooner", home.Id, 1, Day(today.AddDays(2)));
        await client.CreateTaskAsync("dated", web.Id, 3, Day(today));
        await client.CreateTaskAsync("lowest", home.Id, 5, Day(today));

        var keys = (await client.ListTasksAsync()).Items.Select(t => t.Key).ToList();

        Assert.Equal(
            ["HOME-2", "WEB-13", "WEB-12", "WEB-14", "HOME-1", "WEB-1", "WEB-2", "WEB-3", "WEB-4", "WEB-5", "WEB-6",
             "WEB-7", "WEB-8", "WEB-9", "WEB-10", "WEB-11", "HOME-3"],
            keys);
    }

    [Fact]
    public async Task Every_column_sorts_in_both_directions_with_the_key_breaking_ties()
    {
        var (client, _) = await _factory.NewUserAsync();
        var zoo = await client.CreateProjectAsync("Zoo");
        var ant = await client.CreateProjectAsync("Ant");
        var today = ServerToday;
        // Created in this order. Keys: ZOO-1, ANT-1, TASK-1, ZOO-2.
        await client.CreateTaskAsync("banana", zoo.Id, 1, Day(today.AddDays(2)));
        await client.CreateTaskAsync("cherry", ant.Id, 5);
        await client.CreateTaskAsync("Apple", null, 3, Day(today.AddDays(1)));
        var date = await client.CreateTaskAsync("date", zoo.Id, 4, Day(today.AddDays(3)));
        await client.MoveTaskAsync(date.Id, "start");

        async Task<string> Order(string query) => string.Join(' ', await TitlesAsync(client, query));

        Assert.Equal("cherry Apple banana date", await Order("?sort=key"));
        Assert.Equal("date banana Apple cherry", await Order("?sort=key&direction=desc"));
        Assert.Equal("Apple banana cherry date", await Order("?sort=title"));
        Assert.Equal("date cherry banana Apple", await Order("?sort=title&direction=desc"));
        // Workflow order, not the alphabet: to do before in progress.
        Assert.Equal("cherry Apple banana date", await Order("?sort=status"));
        Assert.Equal("date cherry Apple banana", await Order("?sort=status&direction=desc"));
        Assert.Equal("banana Apple date cherry", await Order("?sort=priority"));
        Assert.Equal("cherry date Apple banana", await Order("?sort=priority&direction=desc"));
        Assert.Equal("Apple banana date cherry", await Order("?sort=dueDate"));
        Assert.Equal("date banana Apple cherry", await Order("?sort=dueDate&direction=desc"));
        Assert.Equal("cherry banana date Apple", await Order("?sort=project"));
        Assert.Equal("banana date cherry Apple", await Order("?sort=project&direction=desc"));
        Assert.Equal("date Apple cherry banana", await Order("?sort=created"));
        Assert.Equal("banana cherry Apple date", await Order("?sort=created&direction=asc"));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("dueDate")]
    [InlineData("priority")]
    [InlineData("status")]
    [InlineData("project")]
    public async Task Equal_values_are_ordered_by_key_so_that_pages_neither_repeat_nor_skip(string sort)
    {
        var (client, _) = await _factory.NewUserAsync();
        var keys = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            keys.Add((await client.CreateTaskAsync("same")).Key);
        }

        foreach (var direction in new[] { "asc", "desc" })
        {
            var seen = new List<string>();
            for (var page = 1; page <= 3; page++)
            {
                seen.AddRange((await client.ListTasksAsync($"?sort={sort}&direction={direction}&page={page}&pageSize=2")).Items.Select(t => t.Key));
            }

            Assert.Equal(keys, seen);
        }
    }

    [Fact]
    public async Task Filters_search_sorting_and_paging_work_together_and_the_total_counts_every_match()
    {
        var (client, _) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Project");
        var today = ServerToday;
        for (var i = 1; i <= 3; i++)
        {
            await client.CreateTaskAsync($"match {i}", project.Id, 1, Day(today.AddDays(i)));
        }

        await client.CreateTaskAsync("match other project", priority: 1, dueDate: Day(today.AddDays(1)));
        await client.CreateTaskAsync("match low", project.Id, 5, Day(today.AddDays(1)));
        await client.CreateTaskAsync("match past", project.Id, 1, Day(today.AddDays(-1)));
        await client.CreateTaskAsync("different", project.Id, 1, Day(today.AddDays(1)));
        var done = await client.CreateTaskAsync("match done", project.Id, 1, Day(today.AddDays(1)));
        await client.CompleteTaskAsync(done.Id);

        var result = await client.ListTasksAsync(
            $"?status=open&projectId={project.Id}&priority=1&due=upcoming&today={Day(today)}&q=match&sort=dueDate&direction=desc&page=2&pageSize=2");

        Assert.Equal((3, 2, 2), (result.TotalCount, result.Page, result.PageSize));
        Assert.Equal(["match 1"], result.Items.Select(t => t.Title));
    }
}
