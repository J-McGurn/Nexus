using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Application.Ownership;
using Nexus.Domain.Notes;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

/// <summary>
/// The current user's folders. Every query names the owner as well as relying on the query filter. Projects are only
/// read here, to check that a named project is the caller's and for its name.
/// </summary>
public sealed class NoteFolderService(NexusDbContext db, ICurrentUser currentUser, TimeProvider time) : INoteFolderService
{
    public async Task<ServiceResult<NoteFolderModel>> CreateAsync(
        CreateNoteFolderCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var name = NoteRules.ValidateFolderName(errors, command.Name);
        NoteRules.ValidateAssociation(errors, command.ProjectAssociation);
        if (errors.HasErrors)
        {
            return new ServiceResult<NoteFolderModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var created = await SerializableChange.RunAsync<ServiceResult<Guid>>(
            db,
            async token =>
            {
                var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                var references = CheckReferences(tree, command.ParentFolderId, command.ProjectAssociation);
                if (references is not null)
                {
                    return new ServiceResult<Guid>.Invalid(references);
                }

                var folder = NoteFolder.Create(
                    ownerId,
                    command.ParentFolderId,
                    name,
                    ProjectAssociation.Of(command.ProjectAssociation.Mode, command.ProjectAssociation.ProjectId),
                    await Siblings.NextPositionAsync(db, ownerId, command.ParentFolderId, token),
                    time.GetStorableUtcNow());
                db.NoteFolders.Add(folder);
                await db.SaveChangesAsync(token);
                return new ServiceResult<Guid>.Ok(folder.Id);
            },
            () => new ServiceResult<Guid>.Conflict(),
            cancellationToken);

        return created switch
        {
            ServiceResult<Guid>.Ok ok => await ReadAsync(ownerId, ok.Value, cancellationToken),
            ServiceResult<Guid>.Invalid invalid => new ServiceResult<NoteFolderModel>.Invalid(invalid.Errors),
            _ => new ServiceResult<NoteFolderModel>.Conflict(),
        };
    }

    public async Task<ServiceResult<NoteFolderModel>> UpdateAsync(
        Guid id, UpdateNoteFolderCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var name = NoteRules.ValidateFolderName(errors, command.Name);
        NoteRules.ValidateAssociation(errors, command.ProjectAssociation);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<NoteFolderModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var folder = await db.NoteFolders.SingleOrDefaultAsync(f => f.OwnerId == ownerId && f.Id == id, cancellationToken);
        if (folder is null)
        {
            return new ServiceResult<NoteFolderModel>.NotFound();
        }

        var entry = db.Entry(folder);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<NoteFolderModel>.Conflict();
        }

        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        var references = CheckReferences(tree, parentFolderId: null, command.ProjectAssociation);
        if (references is not null)
        {
            return new ServiceResult<NoteFolderModel>.Invalid(references);
        }

        ConcurrencyToken.SetExpected(entry, version);
        folder.Update(
            name,
            ProjectAssociation.Of(command.ProjectAssociation.Mode, command.ProjectAssociation.ProjectId),
            time.GetStorableUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<NoteFolderModel>.Conflict();
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            // The project was deleted meanwhile.
            return new ServiceResult<NoteFolderModel>.Conflict();
        }

        return await ReadAsync(ownerId, id, cancellationToken);
    }

    public async Task<ServiceResult<MovedItemModel>> MoveAsync(
        Guid id, MoveItemCommand command, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return await SerializableChange.RunAsync<ServiceResult<MovedItemModel>>(
            db,
            async token =>
            {
                var folder = await db.NoteFolders.SingleOrDefaultAsync(f => f.OwnerId == ownerId && f.Id == id, token);
                if (folder is null)
                {
                    return new ServiceResult<MovedItemModel>.NotFound();
                }

                var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                var target = command.ParentFolderId;
                var errors = new ValidationErrors();
                if (target is { } parent && !tree.Folders.ContainsKey(parent))
                {
                    errors.Add("parentFolderId", NoteRules.UnknownFolderMessage);
                }
                else if (target is { } inside && NoteTreeRules.IsSameOrInside(inside, id, tree.Parents))
                {
                    errors.Add("parentFolderId", NoteRules.CycleMessage);
                }

                var others = errors.HasErrors ? [] : await Siblings.LoadAsync(db, ownerId, target, id, token);
                NoteRules.ValidatePosition(errors, command.Position, others.Count);
                if (errors.HasErrors)
                {
                    return new ServiceResult<MovedItemModel>.Invalid(errors.ToDictionary());
                }

                var subtree = NoteTreeRules.Subtree(id, tree.Parents);
                var notes = await db.Notes.AsNoTracking()
                    .Where(n => n.OwnerId == ownerId && n.FolderId != null && subtree.Contains(n.FolderId.Value))
                    .Select(n => new { n.FolderId, n.ProjectMode, n.ProjectId })
                    .ToListAsync(token);

                var position = command.Position ?? others.Count;
                folder.MoveTo(target, position, time.GetStorableUtcNow());
                await db.SaveChangesAsync(token);
                await Siblings.RenumberAsync(db, ownerId, others, position, token);

                var after = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                var changed = subtree.Count(folderId =>
                    tree.Effective(tree.Folders[folderId].Association, tree.Parents[folderId]).ProjectId
                        != after.Effective(after.Folders[folderId].Association, after.Parents[folderId]).ProjectId);
                changed += notes.Count(n =>
                {
                    var own = ProjectAssociation.Of(n.ProjectMode, n.ProjectId);
                    return tree.Effective(own, n.FolderId).ProjectId != after.Effective(own, n.FolderId).ProjectId;
                });

                return new ServiceResult<MovedItemModel>.Ok(new MovedItemModel(id, changed));
            },
            () => new ServiceResult<MovedItemModel>.Conflict(),
            cancellationToken);
    }

    public async Task<ServiceResult<FolderDeletionModel>> DeletionSummaryAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        return tree.Folders.ContainsKey(id)
            ? new ServiceResult<FolderDeletionModel>.Ok(await CountContentsAsync(ownerId, id, tree, cancellationToken))
            : new ServiceResult<FolderDeletionModel>.NotFound();
    }

    public async Task<ServiceResult<FolderDeletionModel>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return await SerializableChange.RunAsync<ServiceResult<FolderDeletionModel>>(
            db,
            async token =>
            {
                var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                if (!tree.Folders.ContainsKey(id))
                {
                    return new ServiceResult<FolderDeletionModel>.NotFound();
                }

                var counts = await CountContentsAsync(ownerId, id, tree, token);
                // The database removes the nested folders, the notes and their attachments in the same statement.
                await db.NoteFolders.Where(f => f.OwnerId == ownerId && f.Id == id).ExecuteDeleteAsync(token);
                return new ServiceResult<FolderDeletionModel>.Ok(counts);
            },
            () => new ServiceResult<FolderDeletionModel>.Conflict(),
            cancellationToken);
    }

    private async Task<FolderDeletionModel> CountContentsAsync(
        Guid ownerId, Guid id, NoteTreeSnapshot tree, CancellationToken cancellationToken)
    {
        var subtree = NoteTreeRules.Subtree(id, tree.Parents);
        var notes = db.Notes.AsNoTracking()
            .Where(n => n.OwnerId == ownerId && n.FolderId != null && subtree.Contains(n.FolderId.Value));
        var attachments = db.NoteAttachments.AsNoTracking()
            .Where(a => a.OwnerId == ownerId && notes.Any(n => n.Id == a.NoteId));

        return new FolderDeletionModel(
            subtree.Count - 1,
            await notes.CountAsync(cancellationToken),
            await attachments.CountAsync(cancellationToken),
            await attachments.SumAsync(a => a.SizeBytes, cancellationToken));
    }

    /// <summary>A folder or project that does not exist and another user's give the same answer.</summary>
    private static IReadOnlyDictionary<string, string[]>? CheckReferences(
        NoteTreeSnapshot tree, Guid? parentFolderId, ProjectAssociationInput association)
    {
        var errors = new ValidationErrors();
        if (parentFolderId is { } parent && !tree.Folders.ContainsKey(parent))
        {
            errors.Add("parentFolderId", NoteRules.UnknownFolderMessage);
        }

        if (association.ProjectId is { } project && !tree.HasProject(project))
        {
            errors.Add("projectAssociation.projectId", NoteRules.UnknownProjectMessage);
        }

        return errors.HasErrors ? errors.ToDictionary() : null;
    }

    private async Task<ServiceResult<NoteFolderModel>> ReadAsync(Guid ownerId, Guid id, CancellationToken cancellationToken)
    {
        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        return tree.Folders.TryGetValue(id, out var folder)
            ? new ServiceResult<NoteFolderModel>.Ok(tree.Model(folder))
            : new ServiceResult<NoteFolderModel>.NotFound();
    }
}
