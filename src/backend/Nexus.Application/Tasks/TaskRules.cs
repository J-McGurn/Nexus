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
    public const string StartAfterDueMessage = "The start date must be on or before the due date.";

    public static (string Title, string? Description) Validate(
        ValidationErrors errors, string? title, string? description, int? priority, DateOnly? startDate, DateOnly? dueDate)
    {
        var normalisedTitle = TextRules.Normalise(title);
        var normalisedDescription = TextRules.NormaliseOptional(description);

        TextRules.RequireText(errors, "title", "title", normalisedTitle, TaskItem.TitleMaxLength);
        TextRules.CheckOptionalText(
            errors, "description", "description", normalisedDescription, TaskItem.DescriptionMaxLength, allowLineBreaks: true);

        if (priority is { } chosen && !TaskPriorities.IsValid(chosen))
        {
            errors.Add("priority", "The priority must be a number from 1 to 5.");
        }

        CheckDate(errors, "startDate", "start date", startDate);
        CheckDate(errors, "dueDate", "due date", dueDate);
        if (startDate > dueDate)
        {
            errors.Add("startDate", StartAfterDueMessage);
        }

        return (normalisedTitle, normalisedDescription);
    }

    public const string DueBeforeStartMessage = "The due date must be on or after the start date.";

    /// <summary>Checks a request that changes only the due date. Removing the date is done by editing the task.</summary>
    public static void ValidateDueDate(ValidationErrors errors, DateOnly? dueDate)
    {
        if (dueDate is null)
        {
            errors.Add("dueDate", "Give a due date.");
        }

        CheckDate(errors, "dueDate", "due date", dueDate);
    }

    /// <summary>Returns the reason to record with a move: null for a move that takes none.</summary>
    public static string? ValidateMove(ValidationErrors errors, TaskMove move, string? reason)
    {
        if (move is not (TaskMove.Block or TaskMove.Cancel))
        {
            return null;
        }

        var text = TextRules.Normalise(reason);
        if (text.Length == 0)
        {
            errors.Add("reason", "Say why.");
        }
        else
        {
            TextRules.CheckOptionalText(errors, "reason", "reason", text, TaskItem.ReasonMaxLength, allowLineBreaks: true);
        }

        return text;
    }

    public static string ValidateComment(ValidationErrors errors, string? text)
    {
        var normalised = TextRules.Normalise(text);
        if (normalised.Length == 0)
        {
            errors.Add("text", "Enter a comment.");
        }
        else
        {
            TextRules.CheckOptionalText(errors, "text", "comment", normalised, TaskComment.TextMaxLength, allowLineBreaks: true);
        }

        return normalised;
    }

    /// <summary>Checks that a date given as today is plausible.</summary>
    public static void CheckToday(ValidationErrors errors, DateOnly today, DateOnly serverToday)
    {
        if (Math.Abs(today.DayNumber - serverToday.DayNumber) > TodayToleranceDays)
        {
            errors.Add("today", "The date given as today is too far from the current date. Check the clock of this device.");
        }
    }

    /// <summary>Checks a list request and returns the search text, or null when there is no search.</summary>
    public static string? ValidateList(ValidationErrors errors, TaskListQuery query, DateOnly serverToday)
    {
        query.Page.Validate(errors);

        if (query.Today is { } today)
        {
            CheckToday(errors, today, serverToday);
        }
        else if (query.Due is not (TaskDueWindow.Any or TaskDueWindow.None))
        {
            errors.Add("today", "Give today's date to filter by due date.");
        }

        return TextRules.CheckSearch(errors, query.Search);
    }

    private static void CheckDate(ValidationErrors errors, string field, string label, DateOnly? date)
    {
        if (date is { } value && (value < TaskItem.DateMinimum || value > TaskItem.DateMaximum))
        {
            errors.Add(field, $"The {label} must be between {TaskItem.DateMinimum:yyyy-MM-dd} and {TaskItem.DateMaximum:yyyy-MM-dd}.");
        }
    }
}
