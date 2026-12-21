using Nexus.Application.Common;
using Nexus.Domain.Projects;

namespace Nexus.Application.Projects;

/// <summary>Validates project input and returns it normalised.</summary>
public static class ProjectRules
{
    public static (string Name, string? Description) Validate(ValidationErrors errors, string? name, string? description)
    {
        var normalisedName = TextRules.Normalise(name);
        var normalisedDescription = TextRules.NormaliseOptional(description);

        TextRules.RequireText(errors, "name", "name", normalisedName, Project.NameMaxLength);
        TextRules.CheckOptionalText(
            errors, "description", "description", normalisedDescription, Project.DescriptionMaxLength, allowLineBreaks: true);

        return (normalisedName, normalisedDescription);
    }
}
