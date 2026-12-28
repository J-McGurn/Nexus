using Nexus.Application.Common;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;

namespace Nexus.Application.Projects;

/// <summary>Validates project input and returns it normalised.</summary>
public static class ProjectRules
{
    public const string PrefixFormatMessage = "The key prefix must be 2 to 10 letters or digits, starting with a letter.";
    public const string PrefixLockedMessage = "The key prefix cannot change once the project has tasks.";

    public static (string Name, string? Description, string? KeyPrefix) Validate(
        ValidationErrors errors, string? name, string? description, string? keyPrefix, DateOnly? targetDate)
    {
        var normalisedName = TextRules.Normalise(name);
        var normalisedDescription = TextRules.NormaliseOptional(description);
        // Typed in either case, stored in capitals.
        var prefix = TextRules.NormaliseOptional(keyPrefix)?.ToUpperInvariant();

        TextRules.RequireText(errors, "name", "name", normalisedName, Project.NameMaxLength);
        TextRules.CheckOptionalText(
            errors, "description", "description", normalisedDescription, Project.DescriptionMaxLength, allowLineBreaks: true);

        if (prefix is not null && !TaskKeySpace.IsValidPrefix(prefix))
        {
            errors.Add("keyPrefix", PrefixFormatMessage);
        }

        CheckTargetDate(errors, targetDate);
        return (normalisedName, normalisedDescription, prefix);
    }

    /// <summary>Checks a request that changes only the target date. Removing it is done by editing the project.</summary>
    public static void ValidateTargetDate(ValidationErrors errors, DateOnly? targetDate)
    {
        if (targetDate is null)
        {
            errors.Add("targetDate", "Give a target date.");
        }

        CheckTargetDate(errors, targetDate);
    }

    private static void CheckTargetDate(ValidationErrors errors, DateOnly? targetDate)
    {
        if (targetDate is { } date && (date < TaskItem.DateMinimum || date > TaskItem.DateMaximum))
        {
            errors.Add("targetDate", $"The target date must be between {TaskItem.DateMinimum:yyyy-MM-dd} and {TaskItem.DateMaximum:yyyy-MM-dd}.");
        }
    }
}
