using Nexus.Domain.Ownership;

namespace Nexus.Domain.Notes;

public enum NoteAttachmentKind
{
    /// <summary>Can be shown inside the note.</summary>
    Image,

    /// <summary>Downloaded, never shown by NEXUS.</summary>
    File,
}

/// <summary>
/// A file that belongs to one note. Its bytes are kept apart, in <see cref="NoteAttachmentContent"/>, so that listing
/// a note's files never reads them.
/// </summary>
public sealed class NoteAttachment : IOwnedByUser
{
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;

    private NoteAttachment()
    {
        FileName = null!;
        ContentType = null!;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid NoteId { get; private set; }

    public string FileName { get; private set; }

    public NoteAttachmentKind Kind { get; private set; }

    /// <summary>The type that the server determined from the file itself.</summary>
    public string ContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    /// <summary>
    /// Since when the saved document has not referred to the file, or null while it does. A file that stays
    /// unreferenced is deleted after a grace period, which leaves time to undo an edit that dropped it.
    /// </summary>
    public DateTimeOffset? UnreferencedUtc { get; private set; }

    public static NoteAttachment Create(
        Guid ownerId, Guid noteId, string fileName, NoteAttachmentKind kind, string contentType, long sizeBytes, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty || noteId == Guid.Empty)
        {
            throw new ArgumentException("An attachment needs an owner and a note.", nameof(noteId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fileName.Length, FileNameMaxLength, nameof(fileName));
        ArgumentOutOfRangeException.ThrowIfLessThan(sizeBytes, 1);

        return new NoteAttachment
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            NoteId = noteId,
            FileName = fileName,
            Kind = kind,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            CreatedUtc = now,
            // Not in the document until a save says so.
            UnreferencedUtc = now,
        };
    }

    public void SetReferenced(bool referenced, DateTimeOffset now)
    {
        if (referenced)
        {
            UnreferencedUtc = null;
        }
        else
        {
            UnreferencedUtc ??= now;
        }
    }
}

/// <summary>The bytes of one attachment.</summary>
public sealed class NoteAttachmentContent : IOwnedByUser
{
    private NoteAttachmentContent()
    {
        Data = null!;
    }

    public NoteAttachmentContent(NoteAttachment attachment, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        ArgumentNullException.ThrowIfNull(data);
        AttachmentId = attachment.Id;
        OwnerId = attachment.OwnerId;
        Data = data;
    }

    public Guid AttachmentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public byte[] Data { get; private set; }
}
