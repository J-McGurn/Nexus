namespace Nexus.Domain.Notes;

/// <summary>Where the project that applies to an item comes from.</summary>
public enum EffectiveProjectSource
{
    /// <summary>No project applies.</summary>
    None,

    /// <summary>The item names the project itself.</summary>
    Explicit,

    /// <summary>A folder above the item names the project.</summary>
    Inherited,
}

/// <param name="SourceFolderId">The folder that names the project, when it is inherited.</param>
public readonly record struct EffectiveProject(Guid? ProjectId, EffectiveProjectSource Source, Guid? SourceFolderId)
{
    public static EffectiveProject None => default;
}

/// <summary>What the rule needs to know about a folder.</summary>
public readonly record struct FolderNode(Guid Id, Guid? ParentFolderId, ProjectAssociation Association);

/// <summary>
/// The one rule for which project applies to a folder or note: its own state if it is explicit, and otherwise the
/// state of the nearest folder above it that is explicit. Nothing is copied to the items below a folder, so moving an
/// item or changing a folder takes effect at once. The walk is iterative, because folders nest to any depth.
/// </summary>
public static class EffectiveProjectResolver
{
    /// <summary>The effective project of every folder, by identifier.</summary>
    public static IReadOnlyDictionary<Guid, EffectiveProject> ResolveFolders(IReadOnlyCollection<FolderNode> folders)
    {
        var byId = folders.ToDictionary(folder => folder.Id);
        var resolved = new Dictionary<Guid, EffectiveProject>(byId.Count);
        var chain = new Stack<FolderNode>();
        var seen = new HashSet<Guid>();

        foreach (var start in byId.Values)
        {
            var current = start;
            while (!resolved.ContainsKey(current.Id) && seen.Add(current.Id))
            {
                chain.Push(current);
                if (current.ParentFolderId is not { } parent || !byId.TryGetValue(parent, out current))
                {
                    break;
                }
            }

            while (chain.Count > 0)
            {
                var folder = chain.Pop();
                resolved[folder.Id] = Resolve(folder.Association, folder.ParentFolderId, resolved);
            }

            seen.Clear();
        }

        return resolved;
    }

    /// <summary>The effective project of an item, given those of the folders.</summary>
    public static EffectiveProject Resolve(
        ProjectAssociation own, Guid? parentFolderId, IReadOnlyDictionary<Guid, EffectiveProject> folders)
    {
        switch (own.Mode)
        {
            case ProjectAssociationMode.Project:
                return new EffectiveProject(own.ProjectId, EffectiveProjectSource.Explicit, null);
            case ProjectAssociationMode.None:
                return EffectiveProject.None;
        }

        if (parentFolderId is not { } parent || !folders.TryGetValue(parent, out var above) || above.ProjectId is null)
        {
            return EffectiveProject.None;
        }

        return new EffectiveProject(
            above.ProjectId,
            EffectiveProjectSource.Inherited,
            above.Source == EffectiveProjectSource.Explicit ? parent : above.SourceFolderId);
    }
}
