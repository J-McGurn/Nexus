namespace Nexus.Domain.Tasks;

/// <summary>Whether a task still needs doing. Not named <c>TaskStatus</c>, which the runtime already uses.</summary>
public enum TaskItemStatus
{
    Open = 0,
    Completed = 1,
}
