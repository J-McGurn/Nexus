using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Application.Ownership;
using Nexus.Domain.Notes;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Notes;

/// <summary>
/// The files of the current user's notes, kept in the database. A file's details and its bytes are in two tables and
/// are written together. Every query names the owner as well as relying on the query filter.
/// </summary>
public sealed class NoteAttachmentService(
    NexusDbContext db, ICurrentUser currentUser, TimeProvider time, IOptions<NoteAttachmentOptions> options)
    : INoteAttachmentService
{
    public async Task<ServiceResult<NoteAttachmentModel>> AddAsync(
        Guid noteId, string? fileName, byte[] data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var ownerId = currentUser.GetRequiredUserId();
        if (!await db.Notes.AsNoTracking().AnyAsync(n => n.OwnerId == ownerId && n.Id == noteId, cancellationToken))
        {
            return new ServiceResult<NoteAttachmentModel>.NotFound();
        }

        var name = AttachmentRules.SanitiseFileName(fileName);
        var type = name.Length == 0 ? null : AttachmentRules.Identify(name, data);
        if (type is null)
        {
            var errors = new ValidationErrors();
            errors.Add("file", data.Length == 0
                ? "The file is empty."
                : $"The file is not of an accepted type, or its content does not match its name. Accepted: {AttachmentRules.AcceptedTypes}.");
            return new ServiceResult<NoteAttachmentModel>.Invalid(errors.ToDictionary());
        }

        var limits = options.Value;
        var limit = type.Kind == NoteAttachmentKind.Image ? limits.MaxImageBytes : limits.MaxFileBytes;
        if (data.LongLength > limit)
        {
            var what = type.Kind == NoteAttachmentKind.Image ? "An image" : "A file";
            return new ServiceResult<NoteAttachmentModel>.Conflict(
                AttachmentRules.FileTooLargeCode, $"{what} can be at most {limit / (1024 * 1024)} MB.");
        }

        // The sum and the insert are one serializable change, so that uploads sent together cannot each find room that
        // only one of them has.
        var added = await SerializableChange.RunAsync<ServiceResult<NoteAttachmentModel>>(
            db,
            async token =>
            {
                if (!await db.Notes.AsNoTracking().AnyAsync(n => n.OwnerId == ownerId && n.Id == noteId, token))
                {
                    // The note was deleted meanwhile.
                    return new ServiceResult<NoteAttachmentModel>.NotFound();
                }

                var used = await db.NoteAttachments.AsNoTracking()
                    .Where(a => a.OwnerId == ownerId)
                    .SumAsync(a => a.SizeBytes, token);
                if (used + data.LongLength > limits.AccountQuotaBytes)
                {
                    return new ServiceResult<NoteAttachmentModel>.Conflict(
                        AttachmentRules.QuotaExceededCode,
                        "Your account has no room for this file. Remove attachments that you no longer need.");
                }

                var attachment = NoteAttachment.Create(
                    ownerId, noteId, name, type.Kind, type.ContentType, data.LongLength, time.GetStorableUtcNow());
                db.NoteAttachments.Add(attachment);
                db.NoteAttachmentContents.Add(new NoteAttachmentContent(attachment, data));
                await db.SaveChangesAsync(token);
                return new ServiceResult<NoteAttachmentModel>.Ok(ToModel(attachment));
            },
            () => new ServiceResult<NoteAttachmentModel>.Conflict(),
            cancellationToken);

        if (added is ServiceResult<NoteAttachmentModel>.Ok)
        {
            await PurgeUnreferencedAsync(db, ownerId, time.GetStorableUtcNow(), limits, cancellationToken);
        }

        return added;
    }

    public async Task<ServiceResult<NoteAttachmentFile>> GetAsync(
        Guid noteId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var file = await db.NoteAttachments.AsNoTracking()
            .Where(a => a.OwnerId == ownerId && a.NoteId == noteId && a.Id == attachmentId)
            .Join(
                db.NoteAttachmentContents.AsNoTracking().Where(c => c.OwnerId == ownerId),
                a => a.Id,
                c => c.AttachmentId,
                (a, c) => new NoteAttachmentFile(a.FileName, a.Kind, a.ContentType, c.Data))
            .SingleOrDefaultAsync(cancellationToken);

        return file is null
            ? new ServiceResult<NoteAttachmentFile>.NotFound()
            : new ServiceResult<NoteAttachmentFile>.Ok(file);
    }

    public async Task<ServiceResult> DeleteAsync(Guid noteId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        // The database removes the content with the row.
        var deleted = await db.NoteAttachments
            .Where(a => a.OwnerId == ownerId && a.NoteId == noteId && a.Id == attachmentId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? new ServiceResult.NotFound() : new ServiceResult.Ok();
    }

    /// <summary>Deletes the owner's files that no saved document has referred to for the whole grace period.</summary>
    internal static Task PurgeUnreferencedAsync(
        NexusDbContext db, Guid ownerId, DateTimeOffset now, NoteAttachmentOptions limits, CancellationToken cancellationToken)
    {
        var cutoff = now.AddHours(-limits.UnreferencedGraceHours);
        return db.NoteAttachments
            .Where(a => a.OwnerId == ownerId && a.UnreferencedUtc != null && a.UnreferencedUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }

    internal static NoteAttachmentModel ToModel(NoteAttachment attachment) => new(
        attachment.Id,
        attachment.FileName,
        attachment.Kind,
        attachment.ContentType,
        attachment.SizeBytes,
        attachment.CreatedUtc,
        attachment.UnreferencedUtc is null);
}
