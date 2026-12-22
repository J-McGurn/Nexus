namespace Nexus.Domain.Tasks;

/// <summary>Priority is a number from 1 to 5, where 1 is the highest.</summary>
public static class TaskPriorities
{
    public const int Highest = 1;
    public const int Default = 3;
    public const int Lowest = 5;

    public static bool IsValid(int priority) => priority is >= Highest and <= Lowest;
}
