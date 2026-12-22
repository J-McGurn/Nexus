using Nexus.Domain.Ownership;

namespace Nexus.Domain.Notes;

/// <summary>
/// A folder of notes and folders. A folder without a parent is at the root. State changes go through methods that
/// take the current time and report whether anything changed.
/// </summary>
public sealed class NoteFolder : IOwnedByUser
{
    public const int NameMaxLength = 120;

    private NoteFolder()
    {
        Name = null!;
    }

    private NoteFolder(Guid ownerId, Guid? parentFolderId, string name, int position, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        ParentFolderId = parentFolderId;
        Name = name;
        Position = position;
        CreatedUtc = now;
        UpdatedUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid? ParentFolderId { get; private set; }

    public string Name { get; private set; }

    /// <summary>The place among the folders and notes that share the parent. It need not be unique.</summary>
    public int Position { get; private set; }

    public ProjectAssociationMode ProjectMode { get; private set; }

    public Guid? ProjectId { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    public ProjectAssociation Association => ProjectAssociation.Of(ProjectMode, ProjectId);

    public static NoteFolder Create(
        Guid ownerId, Guid? parentFolderId, string name, ProjectAssociation association, int position, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A folder needs an owner.", nameof(ownerId));
        }

        GuardName(name);
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        return new NoteFolder(ownerId, parentFolderId, name, position, now)
        {
            ProjectMode = association.Mode,
            ProjectId = association.ProjectId,
        };
    }

    public bool Update(string name, ProjectAssociation association, DateTimeOffset now)
    {
        GuardName(name);
        if (name == Name && association == Association)
        {
            return false;
        }

        Name = name;
        ProjectMode = association.Mode;
        ProjectId = association.ProjectId;
        UpdatedUtc = now;
        return true;
    }

    /// <summary>Whether the folder may go there is decided by <see cref="NoteTreeRules"/>.</summary>
    public bool MoveTo(Guid? parentFolderId, int position, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        if (parentFolderId == Id)
        {
            throw new ArgumentException("A folder cannot be inside itself.", nameof(parentFolderId));
        }

        if (parentFolderId == ParentFolderId && position == Position)
        {
            return false;
        }

        ParentFolderId = parentFolderId;
        Position = position;
        UpdatedUtc = now;
        return true;
    }

    private static void GuardName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > NameMaxLength)
        {
            throw new ArgumentException($"A folder name has at most {NameMaxLength} characters.", nameof(name));
        }
    }
}
