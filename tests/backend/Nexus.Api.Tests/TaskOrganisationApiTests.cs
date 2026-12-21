using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Priority, due windows, title search, sorting and paging of the task list.</summary>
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
        foreach (var priority in new[] { "none", "low", "medium", "high" })
        {
            await client.CreateTaskAsync(priority, priority: priority);
        }

        foreach (var priority in new[] { "none", "low", "medium", "high" })
        {
            Assert.Equal([priority], await TitlesAsync(client, $"?priority={priority}"));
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
        // A completed task is never overdue, whatever its date.
        Assert.Equal(["due"], await TitlesAsync(client, $"?due=overdue&today={Day(today.AddDays(1))}"));

        // The windows combine with the status.
        Assert.Equal(["done", "due"], (await TitlesAsync(client, $"?due=today&status=all&today={Day(today)}")).Order());
        Assert.Equal(["done"], await TitlesAsync(client, $"?due=today&status=completed&today={Day(today)}"));
        Assert.Equal(["undated"], await TitlesAsync(client, "?due=none"));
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
    public async Task Search_looks_at_titles_only_and_has_a_length_limit()
    {
        var (client, _) = await _factory.NewUserAsync();
        await client.CreateTaskAsync("Title", description: "needle");
        await client.CreateTaskAsync(new string('a', 100));

        Assert.Empty(await TitlesAsync(client, "?q=needle"));
        Assert.Equal(2, (await TitlesAsync(client, "?q=%20")).Length);
        Assert.Single(await TitlesAsync(client, $"?q={new string('a', 100)}"));
        Assert.Equal(["q"], (await (await client.GetAsync($"{TasksPath}?q={new string('a', 101)}")).ErrorsAsync()).Keys);
        Assert.Equal(["q"], (await (await client.GetAsync($"{TasksPath}?q=a%00b")).ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Every_sort_works_in_both_directions_with_undated_tasks_last()
    {
        var (client, _) = await _factory.NewUserAsync();
        var today = ServerToday;
        // Created in this order.
        await client.CreateTaskAsync("banana", priority: "high", dueDate: Day(today.AddDays(2)));
        await client.CreateTaskAsync("cherry", priority: "none");
        await client.CreateTaskAsync("Apple", priority: "medium", dueDate: Day(today.AddDays(1)));
        await client.CreateTaskAsync("date", priority: "low", dueDate: Day(today.AddDays(3)));

        Assert.Equal(["date", "Apple", "cherry", "banana"], await TitlesAsync(client, ""));
        Assert.Equal(["date", "Apple", "cherry", "banana"], await TitlesAsync(client, "?sort=created"));
        Assert.Equal(["banana", "cherry", "Apple", "date"], await TitlesAsync(client, "?sort=created&direction=asc"));
        Assert.Equal(["Apple", "banana", "cherry", "date"], await TitlesAsync(client, "?sort=title"));
        Assert.Equal(["date", "cherry", "banana", "Apple"], await TitlesAsync(client, "?sort=title&direction=desc"));
        Assert.Equal(["Apple", "banana", "date", "cherry"], await TitlesAsync(client, "?sort=dueDate"));
        Assert.Equal(["date", "banana", "Apple", "cherry"], await TitlesAsync(client, "?sort=dueDate&direction=desc"));
        Assert.Equal(["banana", "Apple", "date", "cherry"], await TitlesAsync(client, "?sort=priority"));
        Assert.Equal(["cherry", "date", "Apple", "banana"], await TitlesAsync(client, "?sort=priority&direction=asc"));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("dueDate")]
    [InlineData("priority")]
    public async Task Equal_values_are_ordered_by_identifier_so_that_pages_neither_repeat_nor_skip(string sort)
    {
        var (client, _) = await _factory.NewUserAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await client.CreateTaskAsync("same")).Id);
        }

        foreach (var direction in new[] { "asc", "desc" })
        {
            var seen = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                seen.AddRange((await client.ListTasksAsync($"?sort={sort}&direction={direction}&page={page}&pageSize=2")).Items.Select(t => t.Id));
            }

            Assert.Equal(ids.Order(), seen);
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
            await client.CreateTaskAsync($"match {i}", project.Id, "high", Day(today.AddDays(i)));
        }

        await client.CreateTaskAsync("match other project", priority: "high", dueDate: Day(today.AddDays(1)));
        await client.CreateTaskAsync("match low", project.Id, "low", Day(today.AddDays(1)));
        await client.CreateTaskAsync("match past", project.Id, "high", Day(today.AddDays(-1)));
        await client.CreateTaskAsync("different", project.Id, "high", Day(today.AddDays(1)));
        var done = await client.CreateTaskAsync("match done", project.Id, "high", Day(today.AddDays(1)));
        await client.CompleteTaskAsync(done.Id);

        var result = await client.ListTasksAsync(
            $"?status=open&projectId={project.Id}&priority=high&due=upcoming&today={Day(today)}&q=match&sort=dueDate&direction=desc&page=2&pageSize=2");

        Assert.Equal((3, 2, 2), (result.TotalCount, result.Page, result.PageSize));
        Assert.Equal(["match 1"], result.Items.Select(t => t.Title));
    }
}
