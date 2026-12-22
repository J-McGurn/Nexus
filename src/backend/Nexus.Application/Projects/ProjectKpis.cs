using Nexus.Domain.Tasks;

namespace Nexus.Application.Projects;

public enum KpiFormat
{
    Percent,
    Count,
}

/// <summary>A computed key figure. The client shows the figures in the order given.</summary>
/// <param name="Detail">A line under the value, in words.</param>
public sealed record KpiValue(string Key, string Title, KpiFormat Format, int Value, string? Detail);

/// <summary>What the figures are calculated from: one entry for each of a project's tasks.</summary>
public sealed record KpiTask(TaskItemStatus Status, int Priority, DateOnly? DueDate);

/// <summary>
/// The project's key figures, as a list of definitions. A new figure is a new definition here, with its tests. They
/// are calculated when a project is read and never stored.
/// </summary>
public static class ProjectKpis
{
    private sealed record Definition(
        string Key, string Title, KpiFormat Format, Func<IReadOnlyList<KpiTask>, DateOnly, (int Value, string? Detail)> Calculate);

    private static readonly IReadOnlyList<Definition> Definitions =
    [
        new("progress", "Progress", KpiFormat.Percent, Progress),
        new("overdue", "Overdue", KpiFormat.Count, Overdue),
        new("dueSoon", "Due in 7 days", KpiFormat.Count, DueSoon),
    ];

    public static IReadOnlyList<KpiValue> Calculate(IReadOnlyList<KpiTask> tasks, DateOnly today) =>
    [
        .. Definitions.Select(definition =>
        {
            var (value, detail) = definition.Calculate(tasks, today);
            return new KpiValue(definition.Key, definition.Title, definition.Format, value, detail);
        }),
    ];

    // Cancelled tasks are left out of both counts.
    private static (int, string?) Progress(IReadOnlyList<KpiTask> tasks, DateOnly today)
    {
        var total = tasks.Count(t => t.Status != TaskItemStatus.Cancelled);
        var done = tasks.Count(t => t.Status == TaskItemStatus.Done);
        var progress = new ProjectProgress(total, done);
        var detail = total == 0 ? "No tasks yet" : $"{done} of {total} {Plural(total, "task")} done";
        return (progress.Percent, detail);
    }

    private static (int, string?) Overdue(IReadOnlyList<KpiTask> tasks, DateOnly today)
    {
        var late = tasks.Where(t => TaskWorkflow.IsOpen(t.Status) && t.DueDate < today).ToList();
        if (late.Count == 0)
        {
            return (0, "Nothing overdue");
        }

        var days = today.DayNumber - late.Min(t => t.DueDate!.Value.DayNumber);
        return (late.Count, $"Oldest {days} {Plural(days, "day")} late");
    }

    // From today to six days ahead.
    private static (int, string?) DueSoon(IReadOnlyList<KpiTask> tasks, DateOnly today)
    {
        var soon = tasks
            .Where(t => TaskWorkflow.IsOpen(t.Status) && t.DueDate >= today && t.DueDate <= today.AddDays(6))
            .ToList();
        return (soon.Count, $"{soon.Count(t => t.Priority <= 2)} at P1 or P2");
    }

    private static string Plural(int count, string noun) => count == 1 ? noun : noun + "s";
}
