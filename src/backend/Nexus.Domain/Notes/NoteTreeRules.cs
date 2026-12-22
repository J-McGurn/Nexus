namespace Nexus.Domain.Notes;

/// <summary>The kinds of item in the tree. Their order settles a tie in position.</summary>
public enum TreeItemKind
{
    Folder = 0,
    Note = 1,
}

/// <summary>Where one item stands among the items that share its parent. Folders and notes share one order.</summary>
public readonly record struct SiblingKey(int Position, TreeItemKind Kind, Guid Id) : IComparable<SiblingKey>
{
    public int CompareTo(SiblingKey other)
    {
        var byPosition = Position.CompareTo(other.Position);
        if (byPosition != 0)
        {
            return byPosition;
        }

        var byKind = Kind.CompareTo(other.Kind);
        // The identifiers are compared as text, which is how the client compares them.
        return byKind != 0 ? byKind : string.CompareOrdinal(Id.ToString(), other.Id.ToString());
    }
}

/// <summary>Rules about the folder tree. Every walk is iterative, because folders nest to any depth.</summary>
public static class NoteTreeRules
{
    /// <summary>
    /// Whether <paramref name="candidate"/> is the folder itself or lies inside it, so that the folder cannot be moved
    /// there. <paramref name="parents"/> gives the parent of every folder.
    /// </summary>
    public static bool IsSameOrInside(Guid candidate, Guid folderId, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        var seen = new HashSet<Guid>();
        Guid? current = candidate;
        while (current is { } id && seen.Add(id))
        {
            if (id == folderId)
            {
                return true;
            }

            current = parents.GetValueOrDefault(id);
        }

        return false;
    }

    /// <summary>The folder and every folder inside it.</summary>
    public static IReadOnlyList<Guid> Subtree(Guid folderId, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        var children = parents
            .Where(pair => pair.Value is not null)
            .ToLookup(pair => pair.Value!.Value, pair => pair.Key);

        var result = new List<Guid> { folderId };
        var seen = new HashSet<Guid> { folderId };
        for (var i = 0; i < result.Count; i++)
        {
            foreach (var child in children[result[i]])
            {
                if (seen.Add(child))
                {
                    result.Add(child);
                }
            }
        }

        return result;
    }
}
