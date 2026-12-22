using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Application.Ownership;
using Nexus.Domain.Notes;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

/// <summary>
/// The current user's notes. Every query names the owner as well as relying on the query filter. Projects are only
/// read here, to check that a named project is the caller's and for its name.
/// </summary>
public sealed class NoteService(
    NexusDbContext db, ICurrentUser currentUser, TimeProvider time, IOptions<NoteAttachmentOptions> options)
    : INoteService
{
    private const int SnippetLead = 50;
    private const int SnippetLength = 160;

    public async Task<NoteTreeModel> GetTreeAsync(CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        var notes = await db.Notes.AsNoTracking()
            .Where(n => n.OwnerId == ownerId)
            .Select(n => new
            {
                n.Id,
                n.FolderId,
                n.Title,
                n.Position,
                n.ProjectMode,
                n.ProjectId,
                n.CreatedUtc,
                n.UpdatedUtc,
                Version = EF.Property<uint>(n, ConcurrencyToken.ColumnName),
            })
            .ToListAsync(cancellationToken);

        // In the order they are shown: by position, folders before notes on a tie, then identifier.
        var folders = tree.Folders.Values
            .OrderBy(f => new SiblingKey(f.Position, TreeItemKind.Folder, f.Id))
            .Select(tree.Model)
            .ToList();
        var summaries = notes
            .OrderBy(n => new SiblingKey(n.Position, TreeItemKind.Note, n.Id))
            .Select(n => new NoteSummaryModel(
                n.Id,
                n.FolderId,
                n.Title,
                n.Position,
                ConcurrencyToken.Format(n.Version),
                n.CreatedUtc,
                n.UpdatedUtc,
                tree.Describe(ProjectAssociation.Of(n.ProjectMode, n.ProjectId), n.FolderId)))
            .ToList();

        return new NoteTreeModel(folders, summaries);
    }

    public async Task<ServiceResult<NoteModel>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await db.Notes.AsNoTracking()
            .Where(n => n.OwnerId == ownerId && n.Id == id)
            .Select(n => new { Note = n, Version = EF.Property<uint>(n, ConcurrencyToken.ColumnName) })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new ServiceResult<NoteModel>.NotFound();
        }

        var attachments = await db.NoteAttachments.AsNoTracking()
            .Where(a => a.OwnerId == ownerId && a.NoteId == id)
            .OrderBy(a => a.CreatedUtc).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        var note = row.Note;

        return new ServiceResult<NoteModel>.Ok(new NoteModel(
            note.Id,
            note.FolderId,
            note.Title,
            note.Content,
            note.Position,
            ConcurrencyToken.Format(row.Version),
            note.CreatedUtc,
            note.UpdatedUtc,
            tree.Describe(note.Association, note.FolderId),
            [.. attachments.Select(NoteAttachmentService.ToModel)]));
    }

    public async Task<ServiceResult<NoteModel>> CreateAsync(CreateNoteCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var title = NoteRules.ValidateTitle(errors, command.Title);
        NoteRules.ValidateAssociation(errors, command.ProjectAssociation);
        if (errors.HasErrors)
        {
            return new ServiceResult<NoteModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var created = await SerializableChange.RunAsync<ServiceResult<Guid>>(
            db,
            async token =>
            {
                var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                var references = new ValidationErrors();
                if (command.FolderId is { } folder && !tree.Folders.ContainsKey(folder))
                {
                    references.Add("folderId", NoteRules.UnknownFolderMessage);
                }

                if (command.ProjectAssociation.ProjectId is { } project && !tree.HasProject(project))
                {
                    references.Add("projectAssociation.projectId", NoteRules.UnknownProjectMessage);
                }

                if (references.HasErrors)
                {
                    return new ServiceResult<Guid>.Invalid(references.ToDictionary());
                }

                var note = Note.Create(
                    ownerId,
                    command.FolderId,
                    title,
                    ProjectAssociation.Of(command.ProjectAssociation.Mode, command.ProjectAssociation.ProjectId),
                    await Siblings.NextPositionAsync(db, ownerId, command.FolderId, token),
                    time.GetStorableUtcNow());
                db.Notes.Add(note);
                await db.SaveChangesAsync(token);
                return new ServiceResult<Guid>.Ok(note.Id);
            },
            () => new ServiceResult<Guid>.Conflict(),
            cancellationToken);

        return created switch
        {
            ServiceResult<Guid>.Ok ok => await GetAsync(ok.Value, cancellationToken),
            ServiceResult<Guid>.Invalid invalid => new ServiceResult<NoteModel>.Invalid(invalid.Errors),
            _ => new ServiceResult<NoteModel>.Conflict(),
        };
    }

    public async Task<ServiceResult<SavedNoteModel>> SaveAsync(
        Guid id, SaveNoteCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var title = NoteRules.ValidateTitle(errors, command.Title);
        NoteRules.ValidateAssociation(errors, command.ProjectAssociation);
        var version = TextRules.RequireVersion(errors, command.Version);
        NoteContent? content = null;
        if (command.Content is null)
        {
            errors.Add("content", "Send the content of the note.");
        }
        else if (!NoteContentDocument.TryParse(command.Content, out content, out var problem))
        {
            errors.Add("content", problem);
        }

        if (errors.HasErrors)
        {
            return new ServiceResult<SavedNoteModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var note = await db.Notes.SingleOrDefaultAsync(n => n.OwnerId == ownerId && n.Id == id, cancellationToken);
        if (note is null)
        {
            return new ServiceResult<SavedNoteModel>.NotFound();
        }

        var entry = db.Entry(note);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<SavedNoteModel>.Conflict();
        }

        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        if (command.ProjectAssociation.ProjectId is { } projectId && !tree.HasProject(projectId))
        {
            errors.Add("projectAssociation.projectId", NoteRules.UnknownProjectMessage);
            return new ServiceResult<SavedNoteModel>.Invalid(errors.ToDictionary());
        }

        // A document can refer only to the files of its own note, and an image only to an image.
        var attachments = await db.NoteAttachments.Where(a => a.OwnerId == ownerId && a.NoteId == id)
            .ToListAsync(cancellationToken);
        var held = attachments.Select(a => a.Id).ToHashSet();
        var images = attachments.Where(a => a.Kind == NoteAttachmentKind.Image).Select(a => a.Id).ToHashSet();
        if (!content!.FileIds.All(held.Contains) || !content.ImageIds.All(images.Contains))
        {
            return new ServiceResult<SavedNoteModel>.Conflict(
                NoteRules.AttachmentMissingCode, "The note refers to a file that it does not hold.");
        }

        var now = time.GetStorableUtcNow();
        ConcurrencyToken.SetExpected(entry, version);
        note.Update(
            title,
            content,
            ProjectAssociation.Of(command.ProjectAssociation.Mode, command.ProjectAssociation.ProjectId),
            now);
        var referenced = content.ReferencedIds.ToHashSet();
        foreach (var attachment in attachments)
        {
            attachment.SetReferenced(referenced.Contains(attachment.Id), now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<SavedNoteModel>.Conflict();
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            // The project was deleted meanwhile.
            return new ServiceResult<SavedNoteModel>.Conflict();
        }

        await NoteAttachmentService.PurgeUnreferencedAsync(db, ownerId, now, options.Value, cancellationToken);

        return new ServiceResult<SavedNoteModel>.Ok(new SavedNoteModel(
            note.Title,
            ConcurrencyToken.Format(ConcurrencyToken.Read(entry)),
            note.UpdatedUtc,
            tree.Describe(note.Association, note.FolderId)));
    }

    public async Task<ServiceResult<MovedItemModel>> MoveAsync(
        Guid id, MoveItemCommand command, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return await SerializableChange.RunAsync<ServiceResult<MovedItemModel>>(
            db,
            async token =>
            {
                var note = await db.Notes.SingleOrDefaultAsync(n => n.OwnerId == ownerId && n.Id == id, token);
                if (note is null)
                {
                    return new ServiceResult<MovedItemModel>.NotFound();
                }

                var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, token);
                var target = command.ParentFolderId;
                var errors = new ValidationErrors();
                if (target is { } folder && !tree.Folders.ContainsKey(folder))
                {
                    errors.Add("folderId", NoteRules.UnknownFolderMessage);
                }

                var others = errors.HasErrors ? [] : await Siblings.LoadAsync(db, ownerId, target, id, token);
                NoteRules.ValidatePosition(errors, command.Position, others.Count);
                if (errors.HasErrors)
                {
                    return new ServiceResult<MovedItemModel>.Invalid(errors.ToDictionary());
                }

                var before = tree.Effective(note.Association, note.FolderId).ProjectId;
                var position = command.Position ?? others.Count;
                note.MoveTo(target, position, time.GetStorableUtcNow());
                await db.SaveChangesAsync(token);
                await Siblings.RenumberAsync(db, ownerId, others, position, token);

                var changed = tree.Effective(note.Association, target).ProjectId != before ? 1 : 0;
                return new ServiceResult<MovedItemModel>.Ok(new MovedItemModel(id, changed));
            },
            () => new ServiceResult<MovedItemModel>.Conflict(),
            cancellationToken);
    }

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        // The database removes the attachments and their content in the same statement.
        var deleted = await db.Notes.Where(n => n.OwnerId == ownerId && n.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? new ServiceResult.NotFound() : new ServiceResult.Ok();
    }

    public async Task<ServiceResult<PagedResult<NoteSearchHitModel>>> SearchAsync(
        string? search, PageRequest page, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        page.Validate(errors);
        var text = TextRules.CheckSearch(errors, search);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<NoteSearchHitModel>>.Invalid(errors.ToDictionary());
        }

        if (text is null)
        {
            return new ServiceResult<PagedResult<NoteSearchHitModel>>.Ok(
                new PagedResult<NoteSearchHitModel>([], page.Page, page.PageSize, 0));
        }

        var ownerId = currentUser.GetRequiredUserId();
        var pattern = LikePattern.Contains(text);
        var matches = db.Notes.AsNoTracking()
            .Where(n => n.OwnerId == ownerId
                && (EF.Functions.ILike(n.Title, pattern, LikePattern.Escape)
                    || EF.Functions.ILike(n.PlainText, pattern, LikePattern.Escape)));

        var totalCount = await matches.CountAsync(cancellationToken);
        var lowered = text.ToLowerInvariant();
        // The snippet is cut by the database, so that long notes are not loaded to show a few words of each.
        var rows = await matches
            .OrderBy(n => n.Title).ThenBy(n => n.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .Select(n => new
            {
                n.Id,
                n.Title,
                n.FolderId,
                n.UpdatedUtc,
                Start = n.PlainText.ToLower().IndexOf(lowered) > SnippetLead
                    ? n.PlainText.ToLower().IndexOf(lowered) - SnippetLead
                    : 0,
                Snippet = n.PlainText.Substring(
                    n.PlainText.ToLower().IndexOf(lowered) > SnippetLead
                        ? n.PlainText.ToLower().IndexOf(lowered) - SnippetLead
                        : 0,
                    SnippetLength),
                n.PlainText.Length,
            })
            .ToListAsync(cancellationToken);

        var tree = await NoteTreeSnapshot.LoadAsync(db, ownerId, cancellationToken);
        var hits = rows
            .Select(r => new NoteSearchHitModel(
                r.Id,
                r.Title,
                tree.PathTo(r.FolderId),
                Snippet(r.Snippet, r.Start > 0, r.Start + SnippetLength < r.Length),
                r.UpdatedUtc))
            .ToList();

        return new ServiceResult<PagedResult<NoteSearchHitModel>>.Ok(
            new PagedResult<NoteSearchHitModel>(hits, page.Page, page.PageSize, totalCount));
    }

    public async Task ClearProjectAssociationsAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Project associations are cleared only inside the caller's transaction.");
        }

        // The items themselves do not change, so neither does their last-modified instant.
        var ownerId = currentUser.GetRequiredUserId();
        await db.NoteFolders
            .Where(f => f.OwnerId == ownerId && f.ProjectId == projectId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(f => f.ProjectMode, ProjectAssociationMode.None)
                    .SetProperty(f => f.ProjectId, (Guid?)null),
                cancellationToken);
        await db.Notes
            .Where(n => n.OwnerId == ownerId && n.ProjectId == projectId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(n => n.ProjectMode, ProjectAssociationMode.None)
                    .SetProperty(n => n.ProjectId, (Guid?)null),
                cancellationToken);
    }

    private static string Snippet(string text, bool cutBefore, bool cutAfter)
    {
        var line = text.Replace('\n', ' ').Replace('\t', ' ').Trim();
        return line.Length == 0 ? line : (cutBefore ? "…" : string.Empty) + line + (cutAfter ? "…" : string.Empty);
    }
}
