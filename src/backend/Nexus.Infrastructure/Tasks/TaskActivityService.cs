using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

/// <summary>A task's comments and history. History is only read here; it is written where the task changes.</summary>
public sealed class TaskActivityService(NexusDbContext db, ICurrentUser currentUser, TimeProvider time) : ITaskActivityService
{
    public async Task<ServiceResult<PagedResult<HistoryModel>>> HistoryAsync(
        Guid taskId, PageRequest page, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        page.Validate(errors);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<HistoryModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await OwnsTaskAsync(ownerId, taskId, cancellationToken))
        {
            return new ServiceResult<PagedResult<HistoryModel>>.NotFound();
        }

        return await PageAsync(
            db.TaskHistory.AsNoTracking().Where(h => h.OwnerId == ownerId && h.TaskId == taskId), page, cancellationToken);
    }

    public async Task<ServiceResult<PagedResult<HistoryModel>>> ProjectHistoryAsync(
        Guid projectId, PageRequest page, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        page.Validate(errors);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<HistoryModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && p.OwnerId == ownerId, cancellationToken))
        {
            return new ServiceResult<PagedResult<HistoryModel>>.NotFound();
        }

        return await PageAsync(
            db.TaskHistory.AsNoTracking()
                .Where(h => h.OwnerId == ownerId && db.Tasks.Any(t => t.Id == h.TaskId && t.ProjectId == projectId)),
            page,
            cancellationToken);
    }

    public async Task<ServiceResult<PagedResult<FeedItem>>> FeedAsync(
        Guid taskId, PageRequest page, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        page.Validate(errors);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<FeedItem>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await OwnsTaskAsync(ownerId, taskId, cancellationToken))
        {
            return new ServiceResult<PagedResult<FeedItem>>.NotFound();
        }

        // One ordered list of both, paged in the database, and then the entries of that page.
        var changes = db.TaskHistory.AsNoTracking()
            .Where(h => h.OwnerId == ownerId && h.TaskId == taskId)
            .Select(h => new { h.Id, At = h.OccurredUtc, IsComment = false });
        var comments = db.TaskComments.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && c.TaskId == taskId)
            .Select(c => new { c.Id, At = c.CreatedUtc, IsComment = true });
        var both = changes.Concat(comments);

        var totalCount = await both.CountAsync(cancellationToken);
        var entries = await both
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(cancellationToken);

        var changeIds = entries.Where(e => !e.IsComment).Select(e => e.Id).ToList();
        var commentIds = entries.Where(e => e.IsComment).Select(e => e.Id).ToList();
        var changeModels = (await Rows(db.TaskHistory.AsNoTracking().Where(h => h.OwnerId == ownerId && changeIds.Contains(h.Id)))
            .ToListAsync(cancellationToken)).ToDictionary(row => row.Entry.Id, ToModel);
        var commentModels = (await Comments(db.TaskComments.AsNoTracking().Where(c => c.OwnerId == ownerId && commentIds.Contains(c.Id)))
            .ToListAsync(cancellationToken)).ToDictionary(row => row.Comment.Id, ToModel);

        var items = entries
            .Select(e => e.IsComment
                ? new FeedItem(commentModels.GetValueOrDefault(e.Id), null)
                : new FeedItem(null, changeModels.GetValueOrDefault(e.Id)))
            // Something deleted between the two queries is left out.
            .Where(item => item.Comment is not null || item.Change is not null)
            .ToList();

        return new ServiceResult<PagedResult<FeedItem>>.Ok(new PagedResult<FeedItem>(items, page.Page, page.PageSize, totalCount));
    }

    public async Task<ServiceResult<PagedResult<CommentModel>>> CommentsAsync(
        Guid taskId, PageRequest page, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        page.Validate(errors);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<CommentModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await OwnsTaskAsync(ownerId, taskId, cancellationToken))
        {
            return new ServiceResult<PagedResult<CommentModel>>.NotFound();
        }

        var comments = db.TaskComments.AsNoTracking().Where(c => c.OwnerId == ownerId && c.TaskId == taskId);
        var totalCount = await comments.CountAsync(cancellationToken);
        var rows = await Comments(comments.OrderByDescending(c => c.CreatedUtc).ThenByDescending(c => c.Id).Skip(page.Skip).Take(page.PageSize))
            .ToListAsync(cancellationToken);

        return new ServiceResult<PagedResult<CommentModel>>.Ok(
            new PagedResult<CommentModel>([.. rows.Select(ToModel)], page.Page, page.PageSize, totalCount));
    }

    public async Task<ServiceResult<CommentModel>> AddCommentAsync(
        Guid taskId, string? text, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var normalised = TaskRules.ValidateComment(errors, text);
        if (errors.HasErrors)
        {
            return new ServiceResult<CommentModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await OwnsTaskAsync(ownerId, taskId, cancellationToken))
        {
            return new ServiceResult<CommentModel>.NotFound();
        }

        var comment = TaskComment.Create(ownerId, taskId, normalised, time.GetStorableUtcNow());
        db.TaskComments.Add(comment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            return new ServiceResult<CommentModel>.NotFound();
        }

        return new ServiceResult<CommentModel>.Ok(ToModel(comment, ConcurrencyToken.Read(db.Entry(comment))));
    }

    public async Task<ServiceResult<CommentModel>> EditCommentAsync(
        Guid taskId, Guid commentId, string? text, string? version, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var normalised = TaskRules.ValidateComment(errors, text);
        var expected = TextRules.RequireVersion(errors, version);
        if (errors.HasErrors)
        {
            return new ServiceResult<CommentModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var comment = await db.TaskComments.SingleOrDefaultAsync(
            c => c.OwnerId == ownerId && c.TaskId == taskId && c.Id == commentId, cancellationToken);
        if (comment is null)
        {
            return new ServiceResult<CommentModel>.NotFound();
        }

        var entry = db.Entry(comment);
        if (ConcurrencyToken.Read(entry) != expected)
        {
            return new ServiceResult<CommentModel>.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, expected);
        comment.Edit(normalised, time.GetStorableUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<CommentModel>.Conflict();
        }

        return new ServiceResult<CommentModel>.Ok(ToModel(comment, ConcurrencyToken.Read(entry)));
    }

    public async Task<ServiceResult> DeleteCommentAsync(Guid taskId, Guid commentId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var deleted = await db.TaskComments
            .Where(c => c.OwnerId == ownerId && c.TaskId == taskId && c.Id == commentId)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 0 ? new ServiceResult.NotFound() : new ServiceResult.Ok();
    }

    private Task<bool> OwnsTaskAsync(Guid ownerId, Guid taskId, CancellationToken cancellationToken) =>
        db.Tasks.AsNoTracking().AnyAsync(t => t.Id == taskId && t.OwnerId == ownerId, cancellationToken);

    private async Task<ServiceResult<PagedResult<HistoryModel>>> PageAsync(
        IQueryable<TaskHistoryEntry> history, PageRequest page, CancellationToken cancellationToken)
    {
        var totalCount = await history.CountAsync(cancellationToken);
        var rows = await Rows(history.OrderByDescending(h => h.OccurredUtc).ThenByDescending(h => h.Id).Skip(page.Skip).Take(page.PageSize))
            .ToListAsync(cancellationToken);

        return new ServiceResult<PagedResult<HistoryModel>>.Ok(
            new PagedResult<HistoryModel>([.. rows.Select(ToModel)], page.Page, page.PageSize, totalCount));
    }

    private IQueryable<HistoryRow> Rows(IQueryable<TaskHistoryEntry> history) =>
        history.Select(h => new HistoryRow(
            h,
            db.Tasks.Where(t => t.Id == h.TaskId && t.OwnerId == h.OwnerId).Select(t => t.KeyPrefix).First(),
            db.Tasks.Where(t => t.Id == h.TaskId && t.OwnerId == h.OwnerId).Select(t => t.KeyNumber).First(),
            db.Tasks.Where(t => t.Id == h.TaskId && t.OwnerId == h.OwnerId).Select(t => t.Title).First()));

    private static IQueryable<CommentRow> Comments(IQueryable<TaskComment> comments) =>
        comments.Select(c => new CommentRow(c, EF.Property<uint>(c, ConcurrencyToken.ColumnName)));

    private static HistoryModel ToModel(HistoryRow row)
    {
        var entry = row.Entry;
        var moved = entry.Kind == TaskHistoryKind.Moved;
        return new HistoryModel(
            entry.Id,
            entry.TaskId,
            string.Create(CultureInfo.InvariantCulture, $"{row.KeyPrefix}-{row.KeyNumber}"),
            row.Title,
            entry.Kind,
            entry.Field,
            moved ? null : entry.OldValue,
            moved ? null : entry.NewValue,
            entry.Move,
            moved ? Status(entry.OldValue) : null,
            moved ? Status(entry.NewValue) : null,
            entry.Reason,
            entry.CreatedProjectName,
            entry.CreatedPriority,
            entry.OccurredUtc);
    }

    private static TaskItemStatus? Status(string? number) =>
        number is null ? null : (TaskItemStatus)int.Parse(number, CultureInfo.InvariantCulture);

    private static CommentModel ToModel(CommentRow row) => ToModel(row.Comment, row.Version);

    private static CommentModel ToModel(TaskComment comment, uint version) =>
        new(comment.Id, comment.Text, comment.CreatedUtc, comment.EditedUtc, ConcurrencyToken.Format(version));

    private sealed record HistoryRow(TaskHistoryEntry Entry, string KeyPrefix, int KeyNumber, string Title);

    private sealed record CommentRow(TaskComment Comment, uint Version);
}
