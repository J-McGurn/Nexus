using Nexus.Domain.Ownership;

namespace Nexus.Domain.Projects;

/// <summary>
/// A project of one user. The server creates the identifier. State changes go through methods that take the current
/// time and report whether anything changed, so that a repeated request leaves <see cref="UpdatedUtc"/> alone.
/// </summary>
public sealed class Project : IOwnedByUser
{
    public const int NameMaxLength = 120;
    public const int DescriptionMaxLength = 2000;

    private Project()
    {
        Name = null!;
    }

    private Project(Guid ownerId, string name, string? description, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        Name = name;
        Description = description;
        Status = ProjectStatus.Active;
        CreatedUtc = now;
        UpdatedUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public ProjectStatus Status { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    /// <summary>When the project was archived. It has a value exactly when the project is archived.</summary>
    public DateTimeOffset? ArchivedUtc { get; private set; }

    public static Project Create(Guid ownerId, string name, string? description, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A project needs an owner.", nameof(ownerId));
        }

        Guard(name, description);
        return new Project(ownerId, name, description, now);
    }

    public bool Update(string name, string? description, DateTimeOffset now)
    {
        Guard(name, description);
        if (name == Name && description == Description)
        {
            return false;
        }

        Name = name;
        Description = description;
        UpdatedUtc = now;
        return true;
    }

    public bool Archive(DateTimeOffset now)
    {
        if (Status == ProjectStatus.Archived)
        {
            return false;
        }

        Status = ProjectStatus.Archived;
        ArchivedUtc = now;
        UpdatedUtc = now;
        return true;
    }

    public bool Unarchive(DateTimeOffset now)
    {
        if (Status == ProjectStatus.Active)
        {
            return false;
        }

        Status = ProjectStatus.Active;
        ArchivedUtc = null;
        UpdatedUtc = now;
        return true;
    }

    private static void Guard(string name, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > NameMaxLength)
        {
            throw new ArgumentException($"A project name has at most {NameMaxLength} characters.", nameof(name));
        }

        if (description is { Length: > DescriptionMaxLength })
        {
            throw new ArgumentException($"A project description has at most {DescriptionMaxLength} characters.", nameof(description));
        }
    }
}
