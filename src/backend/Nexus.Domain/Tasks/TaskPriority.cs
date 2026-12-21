namespace Nexus.Domain.Tasks;

/// <summary>How important a task is. The values are ordered, and are stored as numbers so that they sort by importance.</summary>
public enum TaskPriority
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}
