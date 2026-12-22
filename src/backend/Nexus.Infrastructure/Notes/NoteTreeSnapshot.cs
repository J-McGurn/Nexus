using Microsoft.EntityFrameworkCore;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

/// <summary>
/// The owner's folders and project names, read once, with the effective project of every folder. Cycle checks, paths
/// and inheritance are all worked out from it in memory, so that no recursive query is needed.
/// </summary>
internal sealed class NoteTreeSnapshot
{
    private readonly IReadOnlyDictionary<Guid, (string Name, bool Archived)> _projects;
    private readonly IReadOnlyDictionary<Guid, EffectiveProject> _effective;

    private NoteTreeSnapshot(
        IReadOnlyDictionary<Guid, FolderRow> folders, IReadOnlyDictionary<Guid, (string Name, bool Archived)> projects)
    {
        Folders = folders;
        _projects = projects;
        Parents = folders.Values.ToDictionary(f => f.Id, f => f.ParentFolderId);
        _effective = EffectiveProjectResolver.ResolveFolders(
            [.. folders.Values.Select(f => new FolderNode(f.Id, f.ParentFolderId, f.Association))]);
    }

    public IReadOnlyDictionary<Guid, FolderRow> Folders { get; }

    public IReadOnlyDictionary<Guid, Guid?> Parents { get; }

    public static async Task<NoteTreeSnapshot> LoadAsync(NexusDbContext db, Guid ownerId, CancellationToken cancellationToken)
    {
        var folders = await db.NoteFolders.AsNoTracking()
            .Where(f => f.OwnerId == ownerId)
            .Select(f => new FolderRow(
                f.Id, f.ParentFolderId, f.Name, f.Position, f.ProjectMode, f.ProjectId, f.CreatedUtc, f.UpdatedUtc,
                EF.Property<uint>(f, ConcurrencyToken.ColumnName)))
            .ToDictionaryAsync(f => f.Id, cancellationToken);

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.OwnerId == ownerId)
            .Select(p => new { p.Id, p.Name, p.Status })
            .ToDictionaryAsync(p => p.Id, p => (p.Name, p.Status == Domain.Projects.ProjectStatus.Archived), cancellationToken);

        return new NoteTreeSnapshot(folders, projects);
    }

    public bool HasProject(Guid projectId) => _projects.ContainsKey(projectId);

    public EffectiveProject Effective(ProjectAssociation own, Guid? parentFolderId) =>
        EffectiveProjectResolver.Resolve(own, parentFolderId, _effective);

    public ProjectAssociationModel Describe(ProjectAssociation own, Guid? parentFolderId)
    {
        var effective = Effective(own, parentFolderId);
        var named = own.ProjectId is { } ownId && _projects.TryGetValue(ownId, out var mine) ? mine : default;
        var applies = effective.ProjectId is { } id && _projects.TryGetValue(id, out var found) ? found : default;

        return new ProjectAssociationModel(
            own.Mode,
            own.ProjectId,
            named.Name,
            named.Archived,
            new EffectiveProjectModel(
                effective.ProjectId,
                applies.Name,
                effective.Source,
                effective.SourceFolderId,
                effective.SourceFolderId is { } source && Folders.TryGetValue(source, out var folder) ? folder.Name : null));
    }

    public NoteFolderModel Model(FolderRow folder) => new(
        folder.Id,
        folder.ParentFolderId,
        folder.Name,
        folder.Position,
        ConcurrencyToken.Format(folder.Version),
        folder.CreatedUtc,
        folder.UpdatedUtc,
        Describe(folder.Association, folder.ParentFolderId));

    /// <summary>The folders from the root down to the given one.</summary>
    public IReadOnlyList<FolderPathModel> PathTo(Guid? folderId)
    {
        var path = new List<FolderPathModel>();
        var seen = new HashSet<Guid>();
        while (folderId is { } id && seen.Add(id) && Folders.TryGetValue(id, out var folder))
        {
            path.Add(new FolderPathModel(folder.Id, folder.Name));
            folderId = folder.ParentFolderId;
        }

        path.Reverse();
        return path;
    }
}

internal sealed record FolderRow(
    Guid Id,
    Guid? ParentFolderId,
    string Name,
    int Position,
    ProjectAssociationMode ProjectMode,
    Guid? ProjectId,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    uint Version)
{
    public ProjectAssociation Association => ProjectAssociation.Of(ProjectMode, ProjectId);
}
