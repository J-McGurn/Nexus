namespace Nexus.Domain.Notes;

/// <summary>How a folder or note says which project it belongs to.</summary>
public enum ProjectAssociationMode
{
    /// <summary>Takes the effective project of the folder it is in, and none at the root.</summary>
    Inherit = 0,

    /// <summary>One named project, whatever the folders above say.</summary>
    Project = 1,

    /// <summary>No project, whatever the folders above say.</summary>
    None = 2,
}

/// <summary>
/// The state that a folder or note holds. It names a project exactly when the mode is
/// <see cref="ProjectAssociationMode.Project"/>. What the state means for one item is worked out by
/// <see cref="EffectiveProjectResolver"/>.
/// </summary>
public readonly record struct ProjectAssociation
{
    private ProjectAssociation(ProjectAssociationMode mode, Guid? projectId)
    {
        Mode = mode;
        ProjectId = projectId;
    }

    public ProjectAssociationMode Mode { get; }

    public Guid? ProjectId { get; }

    /// <summary>The default state.</summary>
    public static ProjectAssociation Inherit => default;

    public static ProjectAssociation None => new(ProjectAssociationMode.None, null);

    public static ProjectAssociation To(Guid projectId) =>
        projectId == Guid.Empty
            ? throw new ArgumentException("A project association needs a project.", nameof(projectId))
            : new ProjectAssociation(ProjectAssociationMode.Project, projectId);

    /// <summary>The state that two stored values describe.</summary>
    public static ProjectAssociation Of(ProjectAssociationMode mode, Guid? projectId) => mode switch
    {
        ProjectAssociationMode.Project when projectId is { } id => To(id),
        ProjectAssociationMode.Inherit when projectId is null => Inherit,
        ProjectAssociationMode.None when projectId is null => None,
        _ => throw new ArgumentException("The project does not fit the association.", nameof(projectId)),
    };
}
