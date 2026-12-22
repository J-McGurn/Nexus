using System.Text.Json;
using System.Text.Json.Nodes;
using Nexus.Domain.Ownership;

namespace Nexus.Domain.Notes;

/// <summary>
/// A note: a title and a rich-text document. The document is the editor's JSON, checked by
/// <see cref="NoteContentDocument"/> before it reaches this class, and the plain text is derived from it for search.
/// </summary>
public sealed class Note : IOwnedByUser
{
    public const int TitleMaxLength = 200;

    private Note()
    {
        Title = null!;
        Content = null!;
        PlainText = null!;
    }

    private Note(Guid ownerId, Guid? folderId, string title, int position, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        FolderId = folderId;
        Title = title;
        Content = NoteContentDocument.Empty;
        PlainText = string.Empty;
        Position = position;
        CreatedUtc = now;
        UpdatedUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    /// <summary>Null when the note is at the root.</summary>
    public Guid? FolderId { get; private set; }

    public string Title { get; private set; }

    /// <summary>The document as JSON.</summary>
    public string Content { get; private set; }

    public string PlainText { get; private set; }

    public int Position { get; private set; }

    public ProjectAssociationMode ProjectMode { get; private set; }

    public Guid? ProjectId { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    public DateTimeOffset UpdatedUtc { get; private set; }

    public ProjectAssociation Association => ProjectAssociation.Of(ProjectMode, ProjectId);

    public static Note Create(
        Guid ownerId, Guid? folderId, string title, ProjectAssociation association, int position, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A note needs an owner.", nameof(ownerId));
        }

        GuardTitle(title);
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        return new Note(ownerId, folderId, title, position, now)
        {
            ProjectMode = association.Mode,
            ProjectId = association.ProjectId,
        };
    }

    public bool Update(string title, NoteContent content, ProjectAssociation association, DateTimeOffset now)
    {
        GuardTitle(title);
        var contentChanged = !SameDocument(Content, content.Json);
        if (title == Title && !contentChanged && association == Association)
        {
            return false;
        }

        Title = title;
        if (contentChanged)
        {
            Content = content.Json;
            PlainText = content.PlainText;
        }

        ProjectMode = association.Mode;
        ProjectId = association.ProjectId;
        UpdatedUtc = now;
        return true;
    }

    public bool MoveTo(Guid? folderId, int position, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        if (folderId == FolderId && position == Position)
        {
            return false;
        }

        FolderId = folderId;
        Position = position;
        UpdatedUtc = now;
        return true;
    }

    // The database keeps the document with its keys reordered, so the texts are compared as JSON.
    private static bool SameDocument(string left, string right)
    {
        var options = new JsonDocumentOptions { MaxDepth = NoteContentDocument.JsonMaxDepth };
        return JsonNode.DeepEquals(JsonNode.Parse(left, documentOptions: options), JsonNode.Parse(right, documentOptions: options));
    }

    private static void GuardTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (title.Length > TitleMaxLength)
        {
            throw new ArgumentException($"A note title has at most {TitleMaxLength} characters.", nameof(title));
        }
    }
}
