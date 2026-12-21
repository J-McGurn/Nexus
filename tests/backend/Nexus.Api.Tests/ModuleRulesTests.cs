using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Common;
using Nexus.Application.Common;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>The entities' own rules. No database and no web framework.</summary>
public class ProjectEntityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Start.AddHours(1);

    [Fact]
    public void A_new_project_is_active_with_a_server_identifier_and_both_timestamps()
    {
        var owner = Guid.NewGuid();

        var project = Project.Create(owner, "Name", "Text", Start);

        Assert.NotEqual(Guid.Empty, project.Id);
        Assert.Equal(owner, project.OwnerId);
        Assert.Equal(ProjectStatus.Active, project.Status);
        Assert.Equal((Start, Start), (project.CreatedUtc, project.UpdatedUtc));
        Assert.Null(project.ArchivedUtc);
    }

    [Fact]
    public void The_factory_refuses_an_empty_owner_and_blank_or_over_long_values()
    {
        var owner = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => Project.Create(Guid.Empty, "Name", null, Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, "  ", null, Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, new string('a', 121), null, Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, "Name", new string('a', 2001), Start));
        Assert.NotNull(Project.Create(owner, new string('a', 120), new string('b', 2000), Start));
    }

    [Fact]
    public void Update_changes_the_timestamp_only_when_something_changes()
    {
        var project = Project.Create(Guid.NewGuid(), "Name", null, Start);

        Assert.False(project.Update("Name", null, Later));
        Assert.Equal(Start, project.UpdatedUtc);

        Assert.True(project.Update("Name", "Now described", Later));
        Assert.Equal(Later, project.UpdatedUtc);
        Assert.Equal(Start, project.CreatedUtc);
        Assert.Throws<ArgumentException>(() => project.Update(" ", null, Later));
    }

    [Fact]
    public void Archive_and_unarchive_keep_the_archive_time_in_step_with_the_status_and_are_idempotent()
    {
        var project = Project.Create(Guid.NewGuid(), "Name", null, Start);

        Assert.False(project.Unarchive(Later));
        Assert.Equal(Start, project.UpdatedUtc);

        Assert.True(project.Archive(Later));
        Assert.Equal((ProjectStatus.Archived, (DateTimeOffset?)Later), (project.Status, project.ArchivedUtc));
        Assert.False(project.Archive(Later.AddDays(1)));
        Assert.Equal(Later, project.UpdatedUtc);

        Assert.True(project.Unarchive(Later.AddDays(2)));
        Assert.Equal(ProjectStatus.Active, project.Status);
        Assert.Null(project.ArchivedUtc);
    }
}

public class TaskItemEntityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Start.AddHours(1);

    private static TaskItem NewTask(Guid? projectId = null) =>
        TaskItem.Create(Guid.NewGuid(), projectId, "Title", null, TaskPriority.None, null, Start);

    [Fact]
    public void A_new_task_is_open_and_keeps_what_it_was_given()
    {
        var project = Guid.NewGuid();
        var due = new DateOnly(2027, 1, 1);

        var task = TaskItem.Create(Guid.NewGuid(), project, "Title", "Text", TaskPriority.High, due, Start);

        Assert.Equal((TaskItemStatus.Open, TaskPriority.High, (DateOnly?)due, (Guid?)project),
            (task.Status, task.Priority, task.DueDate, task.ProjectId));
        Assert.Null(task.CompletedUtc);
    }

    [Fact]
    public void The_factory_refuses_invalid_values()
    {
        var owner = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => TaskItem.Create(Guid.Empty, null, "T", null, TaskPriority.None, null, Start));
        Assert.Throws<ArgumentException>(() => TaskItem.Create(owner, Guid.Empty, "T", null, TaskPriority.None, null, Start));
        Assert.Throws<ArgumentException>(() => TaskItem.Create(owner, null, " ", null, TaskPriority.None, null, Start));
        Assert.Throws<ArgumentException>(() => TaskItem.Create(owner, null, new string('a', 201), null, TaskPriority.None, null, Start));
        Assert.Throws<ArgumentException>(() => TaskItem.Create(owner, null, "T", new string('a', 4001), TaskPriority.None, null, Start));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaskItem.Create(owner, null, "T", null, (TaskPriority)4, null, Start));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TaskItem.Create(owner, null, "T", null, TaskPriority.None, new DateOnly(1999, 12, 31), Start));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TaskItem.Create(owner, null, "T", null, TaskPriority.None, new DateOnly(2101, 1, 1), Start));
        Assert.NotNull(TaskItem.Create(owner, null, "T", null, TaskPriority.None, new DateOnly(2000, 1, 1), Start));
        Assert.NotNull(TaskItem.Create(owner, null, "T", null, TaskPriority.None, new DateOnly(2100, 12, 31), Start));
    }

    [Fact]
    public void Complete_and_reopen_keep_the_completion_time_in_step_with_the_status_and_are_idempotent()
    {
        var task = NewTask();

        Assert.False(task.Reopen(Later));
        Assert.True(task.Complete(Later));
        Assert.Equal((TaskItemStatus.Completed, (DateTimeOffset?)Later), (task.Status, task.CompletedUtc));
        Assert.False(task.Complete(Later.AddDays(1)));
        Assert.Equal(Later, task.UpdatedUtc);

        Assert.True(task.Reopen(Later.AddDays(2)));
        Assert.Equal(TaskItemStatus.Open, task.Status);
        Assert.Null(task.CompletedUtc);
    }

    [Fact]
    public void Update_reports_a_change_to_any_editable_field_and_only_then_moves_the_timestamp()
    {
        var task = NewTask();

        Assert.False(task.Update("Title", null, null, TaskPriority.None, null, Later));
        Assert.Equal(Start, task.UpdatedUtc);

        Assert.True(task.Update("Title", null, null, TaskPriority.Low, null, Later));
        Assert.True(task.Update("Title", null, null, TaskPriority.Low, new DateOnly(2027, 1, 1), Later));
        Assert.True(task.Update("Title", null, Guid.NewGuid(), TaskPriority.Low, new DateOnly(2027, 1, 1), Later));
        Assert.Equal(Later, task.UpdatedUtc);
    }
}

/// <summary>The shared rules of the application layer and the API helpers that every module uses.</summary>
public class ServiceFoundationTests
{
    private static Dictionary<string, string[]> Errors(Action<ValidationErrors> check)
    {
        var errors = new ValidationErrors();
        check(errors);
        return new Dictionary<string, string[]>(errors.ToDictionary());
    }

    [Fact]
    public void Text_is_trimmed_and_an_empty_optional_value_becomes_null()
    {
        Assert.Equal("a  b", TextRules.Normalise("  a  b \r\n"));
        Assert.Equal(string.Empty, TextRules.Normalise(null));
        Assert.Null(TextRules.NormaliseOptional(" \t\n "));
        Assert.Null(TextRules.NormaliseOptional(null));
    }

    [Fact]
    public void Lengths_are_counted_in_utf16_code_units()
    {
        // One emoji is two code units.
        Assert.Empty(Errors(e => TextRules.RequireText(e, "name", "name", "ab😀", 4)));
        Assert.Contains("name", Errors(e => TextRules.RequireText(e, "name", "name", "abc😀", 4)).Keys);
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a\u0007b")]
    [InlineData("a\nb")]
    [InlineData("a\tb")]
    public void A_single_line_value_refuses_control_characters(string value)
    {
        Assert.Contains("name", Errors(e => TextRules.RequireText(e, "name", "name", value, 20)).Keys);
    }

    [Fact]
    public void A_description_allows_line_breaks_and_tabs_only()
    {
        Assert.Empty(Errors(e => TextRules.CheckOptionalText(e, "description", "description", "a\r\n\tb", 20, allowLineBreaks: true)));
        Assert.NotEmpty(Errors(e => TextRules.CheckOptionalText(e, "description", "description", "a\0b", 20, allowLineBreaks: true)));
    }

    [Fact]
    public void Half_of_a_surrogate_pair_is_refused()
    {
        Assert.NotEmpty(Errors(e => TextRules.RequireText(e, "name", "name", "a" + '\ud800', 20)));
        Assert.NotEmpty(Errors(e => TextRules.RequireText(e, "name", "name", '\udc00' + "a", 20)));
        Assert.Empty(Errors(e => TextRules.RequireText(e, "name", "name", "a😀", 20)));
    }

    [Fact]
    public void A_required_value_that_is_missing_says_so()
    {
        Assert.Equal(["Enter a title."], Errors(e => TextRules.RequireText(e, "title", "title", "", 5))["title"]);
    }

    [Theory]
    [InlineData("0", 0u)]
    [InlineData("4294967295", uint.MaxValue)]
    public void A_version_is_a_decimal_number(string value, uint expected)
    {
        var errors = new ValidationErrors();

        Assert.Equal(expected, TextRules.RequireVersion(errors, value));
        Assert.False(errors.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData(" 1")]
    [InlineData("1.0")]
    [InlineData("abc")]
    [InlineData("4294967296")]
    public void Anything_else_is_not_a_version(string? value)
    {
        Assert.Contains("version", Errors(e => TextRules.RequireVersion(e, value)).Keys);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 200, true)]
    [InlineData(1, 201, false)]
    [InlineData(1, 0, false)]
    [InlineData(0, 50, false)]
    [InlineData(-1, 50, false)]
    public void A_page_request_is_checked_and_never_clamped(int page, int pageSize, bool valid)
    {
        Assert.Equal(valid, Errors(new PageRequest(page, pageSize).Validate).Count == 0);
    }

    [Fact]
    public void Page_defaults_and_skip_are_as_agreed_and_a_huge_page_does_not_overflow()
    {
        Assert.Equal((1, 50, 0), (new PageRequest().Page, new PageRequest().PageSize, new PageRequest().Skip));
        Assert.Equal(100, new PageRequest(3, 50).Skip);
        Assert.Equal(int.MaxValue, new PageRequest(int.MaxValue, 200).Skip);
    }

    [Fact]
    public void Errors_are_collected_by_field_without_repeating_a_message()
    {
        var result = Errors(e =>
        {
            e.Add("a", "one");
            e.Add("a", "two");
            e.Add("a", "one");
            e.Add("b", "three");
        });

        Assert.Equal(["one", "two"], result["a"]);
        Assert.Equal(["three"], result["b"]);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(3, 1, 33)]
    [InlineData(3, 2, 66)]
    [InlineData(3, 3, 100)]
    [InlineData(200, 1, 0)]
    [InlineData(200, 199, 99)]
    [InlineData(int.MaxValue, int.MaxValue, 100)]
    public void Progress_is_completed_over_total_as_a_whole_percentage_rounded_down(int total, int completed, int percent)
    {
        Assert.Equal(percent, new ProjectProgress(total, completed).Percent);
    }

    [Theory]
    [InlineData("plain", "%plain%")]
    [InlineData("100%", "%100\\%%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData("a\\b", "%a\\\\b%")]
    [InlineData("\\%_", "%\\\\\\%\\_%")]
    [InlineData("O'Brien \"é\"", "%O'Brien \"é\"%")]
    public void A_search_pattern_escapes_every_wildcard(string text, string expected)
    {
        Assert.Equal(expected, LikePattern.Contains(text));
    }

    [Fact]
    public void Search_text_is_trimmed_limited_and_optional()
    {
        var errors = new ValidationErrors();

        Assert.Null(TextRules.CheckSearch(errors, "   "));
        Assert.Equal("a", TextRules.CheckSearch(errors, " a "));
        TextRules.CheckSearch(errors, " " + new string('a', 100) + " ");
        Assert.False(errors.HasErrors);
        TextRules.CheckSearch(errors, new string('a', 101));
        Assert.Contains("q", errors.ToDictionary().Keys);
    }

    [Fact]
    public void Project_rules_report_every_problem_and_return_normalised_values()
    {
        var errors = new ValidationErrors();
        var (name, description) = ProjectRules.Validate(errors, "  Name  ", "   ");

        Assert.Equal(("Name", null), (name, description));
        Assert.False(errors.HasErrors);

        ProjectRules.Validate(errors, "", new string('a', 2001));
        Assert.Equal(["description", "name"], errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void Task_rules_report_every_problem_and_return_normalised_values()
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(errors, "  Title  ", "  ", null, null);

        Assert.Equal(("Title", null), (title, description));
        Assert.False(errors.HasErrors);

        TaskRules.Validate(errors, " ", new string('a', 4001), (TaskPriority)9, new DateOnly(1999, 1, 1));
        Assert.Equal(["description", "dueDate", "priority", "title"], errors.ToDictionary().Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(-2, true)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(-3, false)]
    [InlineData(3, false)]
    public void Today_must_be_within_two_days_of_the_servers_date(int offset, bool accepted)
    {
        var server = new DateOnly(2026, 12, 31);
        var query = new TaskListQuery(
            TaskStatusFilter.All, new TaskProjectFilter.Any(), new TaskPriorityFilter.Any(), TaskDueWindow.Today,
            server.AddDays(offset), null, TaskSortField.Created, SortDirection.Descending, new PageRequest());

        Assert.Equal(accepted, Errors(e => TaskRules.ValidateList(e, query, server)).Count == 0);
    }

    [Theory]
    [InlineData(TaskDueWindow.Any, false)]
    [InlineData(TaskDueWindow.None, false)]
    [InlineData(TaskDueWindow.Overdue, true)]
    [InlineData(TaskDueWindow.Today, true)]
    [InlineData(TaskDueWindow.Upcoming, true)]
    public void Today_is_required_only_for_the_windows_relative_to_it(TaskDueWindow window, bool required)
    {
        var query = new TaskListQuery(
            TaskStatusFilter.All, new TaskProjectFilter.Any(), new TaskPriorityFilter.Any(), window,
            null, null, TaskSortField.Created, SortDirection.Descending, new PageRequest());

        Assert.Equal(required, Errors(e => TaskRules.ValidateList(e, query, new DateOnly(2026, 12, 21))).ContainsKey("today"));
    }

    [Fact]
    public void Enum_names_are_camel_case_and_parsed_strictly()
    {
        Assert.Equal("dueDate", EnumNames<TaskSortField>.Name(TaskSortField.DueDate));
        Assert.Equal("active, archived, all", EnumNames<ProjectStatusFilter>.List);
        Assert.True(EnumNames<TaskPriority>.TryParse("high", out var priority) && priority == TaskPriority.High);
        foreach (var bad in new[] { "High", "HIGH", "3", "", " high", "urgent" })
        {
            Assert.False(EnumNames<TaskPriority>.TryParse(bad, out _), bad);
        }
    }

    [Theory]
    [InlineData("2028-02-29", true)]
    [InlineData("2026-02-29", false)]
    [InlineData("2026-02-30", false)]
    [InlineData("2026-2-3", false)]
    [InlineData("03/02/2026", false)]
    [InlineData("2026-12-31T00:00:00", false)]
    [InlineData("", false)]
    public void A_date_is_a_real_calendar_date_written_one_way(string value, bool valid)
    {
        var errors = new ValidationErrors();

        var date = QueryParsing.Date(errors, "dueDate", "due date", value);

        Assert.Equal(valid, date is not null);
        Assert.Equal(!valid, errors.HasErrors);
    }

    private static async Task<(int Status, JsonElement? Body, string? Location)> ExecuteAsync(IResult result)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var stream = new MemoryStream();
        context.Response.Body = stream;

        await result.ExecuteAsync(context);

        JsonElement? body = stream.Length == 0 ? null : JsonSerializer.Deserialize<JsonElement>(stream.ToArray());
        return (context.Response.StatusCode, body, context.Response.Headers.Location);
    }

    [Fact]
    public async Task Each_result_maps_to_its_status_body_and_code()
    {
        var ok = await ExecuteAsync(new ServiceResult<int>.Ok(4).ToHttp(value => new { value }));
        Assert.Equal((200, 4), (ok.Status, ok.Body!.Value.GetProperty("value").GetInt32()));

        var created = await ExecuteAsync(new ServiceResult<int>.Ok(4).ToCreated(value => new { value }, value => $"/x/{value}"));
        Assert.Equal((201, "/x/4"), (created.Status, created.Location));

        Assert.Equal(404, (await ExecuteAsync(new ServiceResult<int>.NotFound().ToHttp(v => v))).Status);

        var invalid = await ExecuteAsync(
            new ServiceResult<int>.Invalid(new Dictionary<string, string[]> { ["name"] = ["Enter a name."] }).ToHttp(v => v));
        Assert.Equal(400, invalid.Status);
        Assert.Equal("Enter a name.", invalid.Body!.Value.GetProperty("errors").GetProperty("name")[0].GetString());

        var conflicts = new[]
        {
            await ExecuteAsync(new ServiceResult<int>.Conflict().ToHttp(v => v)),
            await ExecuteAsync(new ServiceResult.Conflict().ToNoContent()),
        };
        Assert.All(conflicts, conflict =>
        {
            Assert.Equal(409, conflict.Status);
            Assert.Equal("concurrency_conflict", conflict.Body!.Value.GetProperty("code").GetString());
            Assert.Equal("The record was changed elsewhere", conflict.Body!.Value.GetProperty("title").GetString());
        });

        Assert.Equal(204, (await ExecuteAsync(new ServiceResult.Ok().ToNoContent())).Status);
        Assert.Equal(404, (await ExecuteAsync(new ServiceResult.NotFound().ToNoContent())).Status);
    }
}
