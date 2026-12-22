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

        var project = Project.Create(owner, "Name", "Text", "NAM", Start);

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

        Assert.Throws<ArgumentException>(() => Project.Create(Guid.Empty, "Name", null, "NAM", Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, "  ", null, "NAM", Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, new string('a', 121), null, "NAM", Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, "Name", new string('a', 2001), "NAM", Start));
        Assert.Throws<ArgumentException>(() => Project.Create(owner, "Name", null, "n", Start));
        Assert.Throws<ArgumentOutOfRangeException>(() => Project.Create(owner, "Name", null, "NAM", Start, new DateOnly(1999, 1, 1)));
        Assert.NotNull(Project.Create(owner, new string('a', 120), new string('b', 2000), "NAM", Start));
    }

    [Fact]
    public void Update_changes_the_timestamp_only_when_something_changes()
    {
        var project = Project.Create(Guid.NewGuid(), "Name", null, "NAM", Start);

        Assert.False(project.Update("Name", null, "NAM", Later));
        Assert.Equal(Start, project.UpdatedUtc);

        Assert.True(project.Update("Name", "Now described", "NAM", Later));
        Assert.Equal(Later, project.UpdatedUtc);
        Assert.Equal(Start, project.CreatedUtc);
        Assert.Throws<ArgumentException>(() => project.Update(" ", null, "NAM", Later));
        Assert.True(project.Update("Name", "Now described", "NEW", Later));
        Assert.True(project.Update("Name", "Now described", "NEW", Later, new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public void Archive_and_unarchive_keep_the_archive_time_in_step_with_the_status_and_are_idempotent()
    {
        var project = Project.Create(Guid.NewGuid(), "Name", null, "NAM", Start);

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
        TaskItem.Create(Guid.NewGuid(), projectId, "WEB", 3, "Title", null, TaskPriorities.Default, null, Start);

    private static TaskItem In(TaskItemStatus status, TaskItemStatus beforeBlock = TaskItemStatus.ToDo)
    {
        var task = NewTask();
        if (status == TaskItemStatus.InProgress || (status == TaskItemStatus.Blocked && beforeBlock == TaskItemStatus.InProgress)
            || status == TaskItemStatus.Done)
        {
            task.Move(TaskMove.Start, null, Start);
        }

        if (status == TaskItemStatus.Done)
        {
            task.Move(TaskMove.Complete, null, Start);
        }

        if (status == TaskItemStatus.Blocked)
        {
            task.Move(TaskMove.Block, "Waiting", Start);
        }

        if (status == TaskItemStatus.Cancelled)
        {
            task.Move(TaskMove.Cancel, "Not needed", Start);
        }

        Assert.Equal(status, task.Status);
        return task;
    }

    [Fact]
    public void A_new_task_is_to_do_with_a_key_and_what_it_was_given()
    {
        var project = Guid.NewGuid();
        var due = new DateOnly(2027, 1, 9);
        var start = new DateOnly(2027, 1, 1);

        var task = TaskItem.Create(Guid.NewGuid(), project, "WEB", 3, "Title", "Text", 1, due, Start, start);

        Assert.Equal((TaskItemStatus.ToDo, 1, (DateOnly?)due, (DateOnly?)start, (Guid?)project, "WEB-3"),
            (task.Status, task.Priority, task.DueDate, task.StartDate, task.ProjectId, task.Key));
        Assert.Null(task.CompletedUtc);
        Assert.Null(task.StatusReason);
    }

    [Fact]
    public void The_factory_refuses_invalid_values()
    {
        var owner = Guid.NewGuid();
        TaskItem Create(
            Guid? by = null, Guid? project = null, string prefix = "WEB", int number = 1, string title = "T",
            string? description = null, int priority = 3, DateOnly? due = null, DateOnly? start = null) =>
            TaskItem.Create(by ?? owner, project, prefix, number, title, description, priority, due, Start, start);

        Assert.Throws<ArgumentException>(() => Create(by: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Create(project: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Create(prefix: " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(number: 0));
        Assert.Throws<ArgumentException>(() => Create(title: " "));
        Assert.Throws<ArgumentException>(() => Create(title: new string('a', 201)));
        Assert.Throws<ArgumentException>(() => Create(description: new string('a', 4001)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(priority: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(priority: 6));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(due: new DateOnly(1999, 12, 31)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(due: new DateOnly(2101, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(due: new DateOnly(2027, 1, 1), start: new DateOnly(2027, 1, 2)));
        Assert.NotNull(Create(due: new DateOnly(2027, 1, 1), start: new DateOnly(2027, 1, 1), priority: 5));
        Assert.NotNull(Create(start: new DateOnly(2027, 1, 1)));
    }

    // The table of section 7.3 of the workflow: what is offered in each status, and where.
    [Theory]
    [InlineData(TaskItemStatus.ToDo, TaskItemStatus.ToDo, "Start:Next>InProgress Block:More>Blocked! Cancel:More>Cancelled!")]
    [InlineData(TaskItemStatus.InProgress, TaskItemStatus.ToDo, "Complete:Next>Done Return:Previous>ToDo Block:More>Blocked! Cancel:More>Cancelled!")]
    [InlineData(TaskItemStatus.Blocked, TaskItemStatus.ToDo, "Unblock:Previous>ToDo Cancel:More>Cancelled!")]
    [InlineData(TaskItemStatus.Blocked, TaskItemStatus.InProgress, "Unblock:Previous>InProgress Cancel:More>Cancelled!")]
    [InlineData(TaskItemStatus.Done, TaskItemStatus.ToDo, "Reopen:Previous>InProgress")]
    [InlineData(TaskItemStatus.Cancelled, TaskItemStatus.ToDo, "Reopen:Previous>ToDo")]
    public void Each_status_allows_exactly_its_moves(TaskItemStatus status, TaskItemStatus beforeBlock, string expected)
    {
        var moves = string.Join(' ', In(status, beforeBlock).AllowedMoves()
            .Select(m => $"{m.Move}:{m.Control}>{m.To}{(m.NeedsReason ? "!" : "")}"));

        Assert.Equal(expected, moves);
    }

    [Theory]
    [InlineData(TaskItemStatus.ToDo)]
    [InlineData(TaskItemStatus.InProgress)]
    [InlineData(TaskItemStatus.Blocked)]
    [InlineData(TaskItemStatus.Done)]
    [InlineData(TaskItemStatus.Cancelled)]
    public void A_move_that_is_not_allowed_is_refused_and_changes_nothing(TaskItemStatus status)
    {
        foreach (var move in Enum.GetValues<TaskMove>())
        {
            var task = In(status);
            if (task.AllowedMoves().Any(m => m.Move == move))
            {
                continue;
            }

            Assert.Null(task.Move(move, "reason", Later));
            Assert.Equal((status, Start), (task.Status, task.UpdatedUtc));
        }
    }

    [Theory]
    [InlineData(TaskItemStatus.ToDo)]
    [InlineData(TaskItemStatus.InProgress)]
    public void Unblock_returns_to_the_status_before_the_block(TaskItemStatus before)
    {
        var task = In(TaskItemStatus.Blocked, before);
        Assert.Equal(((TaskItemStatus?)before, "Waiting"), (task.StatusBeforeBlock, task.StatusReason));

        var change = task.Move(TaskMove.Unblock, null, Later);

        Assert.Equal((before, null, null), (task.Status, task.StatusBeforeBlock, task.StatusReason));
        Assert.Equal((TaskItemStatus.Blocked, before), (change!.From, change.To));
    }

    [Fact]
    public void Completion_time_and_reason_follow_the_status()
    {
        var task = In(TaskItemStatus.InProgress);
        task.Move(TaskMove.Complete, "ignored", Later);
        Assert.Equal(((DateTimeOffset?)Later, null), (task.CompletedUtc, task.StatusReason));

        task.Move(TaskMove.Reopen, null, Later.AddHours(1));
        Assert.Equal((TaskItemStatus.InProgress, null), (task.Status, task.CompletedUtc));

        task.Move(TaskMove.Cancel, "Dropped", Later);
        Assert.Equal("Dropped", task.StatusReason);
        task.Move(TaskMove.Reopen, null, Later);
        Assert.Equal((TaskItemStatus.ToDo, null), (task.Status, task.StatusReason));
    }

    [Theory]
    [InlineData(TaskMove.Block)]
    [InlineData(TaskMove.Cancel)]
    public void Blocking_and_cancelling_need_a_reason(TaskMove move)
    {
        var task = NewTask();

        Assert.ThrowsAny<ArgumentException>(() => task.Move(move, null, Later));
        Assert.ThrowsAny<ArgumentException>(() => task.Move(move, "  ", Later));
        Assert.Throws<ArgumentException>(() => task.Move(move, new string('a', 501), Later));
        Assert.Equal(TaskItemStatus.ToDo, task.Status);
    }

    [Fact]
    public void Update_reports_each_changed_field_with_its_old_and_new_value()
    {
        var project = Guid.NewGuid();
        var task = NewTask();

        Assert.Empty(task.Update("Title", null, null, 3, null, Later));
        Assert.Equal(Start, task.UpdatedUtc);

        var changes = task.Update("New", "Text", project, 1, new DateOnly(2027, 2, 2), Later, new DateOnly(2027, 2, 1));

        Assert.Equal(
            [
                new(TaskField.Title, "Title", "New"),
                new(TaskField.Description, null, "Text"),
                new(TaskField.Priority, "3", "1"),
                new(TaskField.StartDate, null, "2027-02-01"),
                new(TaskField.DueDate, null, "2027-02-02"),
                new TaskFieldChange(TaskField.Project, null, project.ToString()),
            ],
            changes);
        Assert.Equal(Later, task.UpdatedUtc);
        Assert.Equal("WEB-3", task.Key);
        Assert.Equal(new TaskFieldChange(TaskField.Project, project.ToString(), null), task.Unlink(Later));
        Assert.Null(task.Unlink(Later));
    }
}

public class ProjectKpiTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private static KpiTask Due(TaskItemStatus status, int? days, int priority = 3) =>
        new(status, priority, days is { } offset ? Today.AddDays(offset) : null);

    private static string Describe(KpiTask[] tasks) =>
        string.Join(" | ", ProjectKpis.Calculate(tasks, Today).Select(k => $"{k.Key}={k.Value} ({k.Detail})"));

    [Fact]
    public void The_figures_come_in_order_with_their_formats()
    {
        var figures = ProjectKpis.Calculate([], Today);

        Assert.Equal(["progress", "overdue", "dueSoon"], figures.Select(k => k.Key));
        Assert.Equal(["Progress", "Overdue", "Due in 7 days"], figures.Select(k => k.Title));
        Assert.Equal([KpiFormat.Percent, KpiFormat.Count, KpiFormat.Count], figures.Select(k => k.Format));
        Assert.Equal("progress=0 (No tasks yet) | overdue=0 (Nothing overdue) | dueSoon=0 (0 at P1 or P2)", Describe([]));
    }

    [Fact]
    public void Progress_leaves_cancelled_tasks_out_of_both_counts()
    {
        KpiTask[] tasks = [Due(TaskItemStatus.Done, null), Due(TaskItemStatus.ToDo, null), Due(TaskItemStatus.Cancelled, -3)];

        Assert.StartsWith("progress=50 (1 of 2 tasks done)", Describe(tasks));
    }

    [Fact]
    public void Overdue_counts_open_tasks_before_today_and_says_how_old_the_oldest_is()
    {
        KpiTask[] tasks =
        [
            Due(TaskItemStatus.ToDo, -7),
            Due(TaskItemStatus.Blocked, -1),
            Due(TaskItemStatus.InProgress, 0),
            Due(TaskItemStatus.Done, -30),
            Due(TaskItemStatus.Cancelled, -30),
        ];

        Assert.Contains("overdue=2 (Oldest 7 days late)", Describe(tasks));
        Assert.Contains("overdue=1 (Oldest 1 day late)", Describe([Due(TaskItemStatus.ToDo, -1)]));
    }

    [Fact]
    public void Due_soon_counts_open_tasks_from_today_to_six_days_ahead()
    {
        KpiTask[] tasks =
        [
            Due(TaskItemStatus.ToDo, 0, priority: 1),
            Due(TaskItemStatus.InProgress, 6, priority: 2),
            Due(TaskItemStatus.Blocked, 3, priority: 3),
            Due(TaskItemStatus.ToDo, 7, priority: 1),
            Due(TaskItemStatus.ToDo, -1, priority: 1),
            Due(TaskItemStatus.Done, 2, priority: 1),
            Due(TaskItemStatus.ToDo, null, priority: 1),
        ];

        Assert.EndsWith("dueSoon=3 (2 at P1 or P2)", Describe(tasks));
    }

    [Theory]
    [InlineData("Website relaunch", "WEB WR WEB2")]
    [InlineData("Home", "HOM HOM2")]
    [InlineData("  big red bus ", "BIG BRB BIG2")]
    [InlineData("2027 plans", "PRJ PRJ2")]
    [InlineData("X", "PRJ PRJ2")]
    [InlineData("éàü", "PRJ PRJ2")]
    [InlineData(null, "PRJ PRJ2")]
    public void A_prefix_is_suggested_from_the_first_word_then_the_initials_then_numbers(string? name, string expected)
    {
        var candidates = KeyPrefixSuggestion.Candidates(name).Take(expected.Split(' ').Length).ToList();

        Assert.Equal(expected, string.Join(' ', candidates));
        Assert.All(candidates, c => Assert.True(TaskKeySpace.IsValidPrefix(c)));
    }

    [Theory]
    [InlineData("WEB", true)]
    [InlineData("A1", true)]
    [InlineData("ABCDEFGHIJ", true)]
    [InlineData("A", false)]
    [InlineData("ABCDEFGHIJK", false)]
    [InlineData("1AB", false)]
    [InlineData("web", false)]
    [InlineData("W-B", false)]
    [InlineData("ÉB", false)]
    [InlineData(null, false)]
    public void A_prefix_is_capital_letters_and_digits_starting_with_a_letter(string? prefix, bool valid)
    {
        Assert.Equal(valid, TaskKeySpace.IsValidPrefix(prefix));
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
        var (name, description, prefix) = ProjectRules.Validate(errors, "  Name  ", "   ", " web ", null);

        Assert.Equal(("Name", null, "WEB"), (name, description, prefix));
        Assert.False(errors.HasErrors);

        ProjectRules.Validate(errors, "", new string('a', 2001), "!", new DateOnly(1900, 1, 1));
        Assert.Equal(["description", "keyPrefix", "name", "targetDate"], errors.ToDictionary().Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Task_rules_report_every_problem_and_return_normalised_values()
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(errors, "  Title  ", "  ", null, null, null);

        Assert.Equal(("Title", null), (title, description));
        Assert.False(errors.HasErrors);

        TaskRules.Validate(errors, " ", new string('a', 4001), 9, new DateOnly(1999, 1, 1), new DateOnly(2101, 1, 1));
        Assert.Equal(["description", "dueDate", "priority", "startDate", "title"], errors.ToDictionary().Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(TaskMove.Block, "  why  ", "why", true)]
    [InlineData(TaskMove.Cancel, "a\nb", "a\nb", true)]
    [InlineData(TaskMove.Block, "  ", "", false)]
    [InlineData(TaskMove.Cancel, null, "", false)]
    [InlineData(TaskMove.Start, "ignored", null, true)]
    public void A_reason_is_required_to_block_or_cancel_and_ignored_otherwise(TaskMove move, string? given, string? kept, bool valid)
    {
        var errors = new ValidationErrors();

        Assert.Equal(kept, TaskRules.ValidateMove(errors, move, given));
        Assert.Equal(valid, !errors.HasErrors);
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
            [], new TaskProjectFilter.Any(), null, TaskDueWindow.Today, server.AddDays(offset), null,
            TaskSortField.Default, SortDirection.Ascending, new PageRequest());

        Assert.Equal(accepted, Errors(e => TaskRules.ValidateList(e, query, server)).Count == 0);
    }

    [Theory]
    [InlineData(TaskDueWindow.Any, false)]
    [InlineData(TaskDueWindow.None, false)]
    [InlineData(TaskDueWindow.Overdue, true)]
    [InlineData(TaskDueWindow.Today, true)]
    [InlineData(TaskDueWindow.Upcoming, true)]
    [InlineData(TaskDueWindow.Attention, true)]
    public void Today_is_required_only_for_the_windows_relative_to_it(TaskDueWindow window, bool required)
    {
        var query = new TaskListQuery(
            [], new TaskProjectFilter.Any(), null, window, null, null,
            TaskSortField.Default, SortDirection.Ascending, new PageRequest());

        Assert.Equal(required, Errors(e => TaskRules.ValidateList(e, query, new DateOnly(2026, 12, 21))).ContainsKey("today"));
    }

    [Fact]
    public void Enum_names_are_camel_case_and_parsed_strictly()
    {
        Assert.Equal("dueDate", EnumNames<TaskSortField>.Name(TaskSortField.DueDate));
        Assert.Equal("active, archived, all", EnumNames<ProjectStatusFilter>.List);
        Assert.True(EnumNames<TaskItemStatus>.TryParse("inProgress", out var status) && status == TaskItemStatus.InProgress);
        foreach (var bad in new[] { "InProgress", "INPROGRESS", "1", "", " inProgress", "open" })
        {
            Assert.False(EnumNames<TaskItemStatus>.TryParse(bad, out _), bad);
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

        var refused = await ExecuteAsync(new ServiceResult<int>.Conflict("move_not_allowed", "Not now.").ToHttp(v => v));
        Assert.Equal((409, "move_not_allowed"), (refused.Status, refused.Body!.Value.GetProperty("code").GetString()));
        Assert.Equal("Not now.", refused.Body!.Value.GetProperty("detail").GetString());

        Assert.Equal(204, (await ExecuteAsync(new ServiceResult.Ok().ToNoContent())).Status);
        Assert.Equal(404, (await ExecuteAsync(new ServiceResult.NotFound().ToNoContent())).Status);
    }
}
