using Nexus.Application.Common;
using Nexus.Domain.Notes;

namespace Nexus.Application.Notes;

/// <summary>Validates note and folder input and returns it normalised.</summary>
public static class NoteRules
{
    public const string UnknownProjectMessage = "Choose one of your projects.";
    public const string UnknownFolderMessage = "Choose one of your folders.";
    public const string CycleMessage = "A folder cannot be moved into itself or into one of its own subfolders.";
    public const string AttachmentMissingCode = "attachment_missing";

    public static string ValidateFolderName(ValidationErrors errors, string? name)
    {
        var normalised = TextRules.Normalise(name);
        TextRules.RequireText(errors, "name", "name", normalised, NoteFolder.NameMaxLength);
        return normalised;
    }

    public static string ValidateTitle(ValidationErrors errors, string? title)
    {
        var normalised = TextRules.Normalise(title);
        TextRules.RequireText(errors, "title", "title", normalised, Note.TitleMaxLength);
        return normalised;
    }

    /// <summary>Checks that the parts fit together. Whether the project is the caller's is checked by the service.</summary>
    public static void ValidateAssociation(ValidationErrors errors, ProjectAssociationInput input)
    {
        if (input.Mode == ProjectAssociationMode.Project)
        {
            if (input.ProjectId is null || input.ProjectId == Guid.Empty)
            {
                errors.Add("projectAssociation.projectId", UnknownProjectMessage);
            }
        }
        else if (input.ProjectId is not null)
        {
            errors.Add("projectAssociation.projectId", "A project is given only with the mode \"project\".");
        }
    }

    public static void ValidatePosition(ValidationErrors errors, int? position, int siblingCount)
    {
        if (position is { } value && (value < 0 || value > siblingCount))
        {
            errors.Add("position", "The position is outside the list.");
        }
    }
}
