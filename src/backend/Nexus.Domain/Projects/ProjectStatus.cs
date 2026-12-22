namespace Nexus.Domain.Projects;

/// <summary>Whether a project is current or has been put away. An archived project stays fully accessible.</summary>
public enum ProjectStatus
{
    Active = 0,
    Archived = 1,
}
