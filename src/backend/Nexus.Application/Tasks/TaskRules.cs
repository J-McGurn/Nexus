using Nexus.Application.Common;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Tasks;

/// <summary>Validates task input and returns it normalised.</summary>
public static class TaskRules
{
    /// <summary>
    /// How far the caller's date may differ from the server's UTC date. Time zones differ from UTC by less than a
    /// day, so two days is generous for a real clock and still rejects a wrong one.
    /// </summary>
    public const int TodayToleranceDays = 2;

    public const string InvalidProjectMessage = "Choose one of your projects.";

    public static string DueDateRangeMessage =>
        $"The due date must be between {TaskItem.DueDateMinimum:yyyy-MM-dd} and {TaskItem.DueDateMaximum:yyyy-MM-dd}.";

    public static (string Title, string? Description) Validate(
        ValidationErrors errors, string? title, string? description, TaskPriority? priority, DateOnly? dueDate)
    {
        var normalisedTitle = TextRules.Normalise(title);
        var normalisedDescription = TextRules.NormaliseOptional(description);

        TextRules.RequireText(errors, "title", "title", normalisedTitle, TaskItem.TitleMaxLength);
        TextRules.CheckOptionalText(
            errors, "description", "description", normalisedDescription, TaskItem.DescriptionMaxLength, allowLineBreaks: true);

        if (priority is { } chosen && !Enum.IsDefined(chosen))
        {
            errors.Add("priority", "The priority is not valid.");
        }

        if (dueDate is { } due && (due < TaskItem.DueDateMinimum || due > TaskItem.DueDateMaximum))
        {
            errors.Add("dueDate", DueDateRangeMessage);
        }

        return (normalisedTitle, normalisedDescription);
    }

    /// <summary>Checks a list request and returns the search text, or null when there is no search.</summary>
    public static string? ValidateList(ValidationErrors errors, TaskListQuery query, DateOnly serverToday)
    {
        query.Page.Validate(errors);

        if (query.Today is { } today)
        {
            if (Math.Abs(today.DayNumber - serverToday.DayNumber) > TodayToleranceDays)
            {
                errors.Add("today", "The date given as today is too far from the current date. Check the clock of this device.");
            }
        }
        else if (query.Due is TaskDueWindow.Overdue or TaskDueWindow.Today or TaskDueWindow.Upcoming)
        {
            errors.Add("today", "Give today's date to filter by due date.");
        }

        return TextRules.CheckSearch(errors, query.Search);
    }
}
