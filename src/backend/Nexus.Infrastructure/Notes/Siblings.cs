using Microsoft.EntityFrameworkCore;
using Nexus.Domain.Notes;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

/// <summary>The one order that the folders and notes with the same parent share.</summary>
internal static class Siblings
{
    /// <summary>The place after the last item of the parent.</summary>
    public static async Task<int> NextPositionAsync(
        NexusDbContext db, Guid ownerId, Guid? parentFolderId, CancellationToken cancellationToken)
    {
        var lastFolder = await db.NoteFolders
            .Where(f => f.OwnerId == ownerId && f.ParentFolderId == parentFolderId)
            .MaxAsync(f => (int?)f.Position, cancellationToken);
        var lastNote = await db.Notes
            .Where(n => n.OwnerId == ownerId && n.FolderId == parentFolderId)
            .MaxAsync(n => (int?)n.Position, cancellationToken);

        return Math.Max(lastFolder ?? -1, lastNote ?? -1) + 1;
    }

    /// <summary>The items of the parent in their order, leaving out the one that is being moved.</summary>
    public static async Task<List<SiblingKey>> LoadAsync(
        NexusDbContext db, Guid ownerId, Guid? parentFolderId, Guid movingId, CancellationToken cancellationToken)
    {
        var folders = await db.NoteFolders
            .Where(f => f.OwnerId == ownerId && f.ParentFolderId == parentFolderId && f.Id != movingId)
            .Select(f => new SiblingKey(f.Position, TreeItemKind.Folder, f.Id))
            .ToListAsync(cancellationToken);
        var notes = await db.Notes
            .Where(n => n.OwnerId == ownerId && n.FolderId == parentFolderId && n.Id != movingId)
            .Select(n => new SiblingKey(n.Position, TreeItemKind.Note, n.Id))
            .ToListAsync(cancellationToken);

        List<SiblingKey> all = [.. folders, .. notes];
        all.Sort();
        return all;
    }

    /// <summary>
    /// Numbers the other items from 0, leaving a gap at <paramref name="gap"/> for the moved one. Only the items whose
    /// number changes are written, and writing a number is not a change to the item itself.
    /// </summary>
    public static async Task RenumberAsync(
        NexusDbContext db, Guid ownerId, IReadOnlyList<SiblingKey> others, int gap, CancellationToken cancellationToken)
    {
        for (var index = 0; index < others.Count; index++)
        {
            var position = index < gap ? index : index + 1;
            var item = others[index];
            if (item.Position == position)
            {
                continue;
            }

            if (item.Kind == TreeItemKind.Folder)
            {
                await db.NoteFolders
                    .Where(f => f.OwnerId == ownerId && f.Id == item.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(f => f.Position, position), cancellationToken);
            }
            else
            {
                await db.Notes
                    .Where(n => n.OwnerId == ownerId && n.Id == item.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(n => n.Position, position), cancellationToken);
            }
        }
    }
}
