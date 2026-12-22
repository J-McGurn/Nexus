using Nexus.Domain.Ownership;

namespace Nexus.Domain.Tasks;

/// <summary>
/// The numbering behind one key prefix of one user. It outlives the project that chose the prefix, so that a prefix
/// is never reused and a number is never issued twice.
/// </summary>
public sealed class TaskKeySpace : IOwnedByUser
{
    public const int PrefixMinLength = 2;
    public const int PrefixMaxLength = 10;

    /// <summary>The prefix of tasks that are created outside any project. No project can choose it.</summary>
    public const string UnfiledPrefix = "TASK";

    private TaskKeySpace()
    {
        Prefix = null!;
    }

    public TaskKeySpace(Guid ownerId, string prefix)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A key space needs an owner.", nameof(ownerId));
        }

        if (!IsValidPrefix(prefix))
        {
            throw new ArgumentException("The prefix is not valid.", nameof(prefix));
        }

        OwnerId = ownerId;
        Prefix = prefix;
    }

    public Guid OwnerId { get; private set; }

    public string Prefix { get; private set; }

    /// <summary>The last number issued. It only goes up.</summary>
    public int LastNumber { get; private set; }

    /// <summary>The next number, for a space that is being created. Existing spaces are counted up in the database.</summary>
    public int Issue() => ++LastNumber;

    /// <summary>2 to 10 capital letters and digits, starting with a letter.</summary>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is { Length: >= PrefixMinLength and <= PrefixMaxLength }
        && char.IsAsciiLetterUpper(prefix[0])
        && prefix.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c));
}
