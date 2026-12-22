using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests.Support;

internal sealed record EffectiveDto(
    Guid? ProjectId, string? ProjectName, string Source, Guid? SourceFolderId, string? SourceFolderName);

internal sealed record AssociationDto(
    string Mode, Guid? ProjectId, string? ProjectName, bool ProjectArchived, EffectiveDto Effective);

internal sealed record FolderDto(
    Guid Id,
    Guid? ParentFolderId,
    string Name,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    AssociationDto ProjectAssociation);

internal sealed record NoteSummaryDto(
    Guid Id,
    Guid? FolderId,
    string Title,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    AssociationDto ProjectAssociation);

internal sealed record TreeDto(List<FolderDto> Folders, List<NoteSummaryDto> Notes)
{
    /// <summary>The names and titles under a parent, in the order the client shows them.</summary>
    public string Under(Guid? parent) => string.Join(
        ", ",
        Folders.Where(f => f.ParentFolderId == parent).Select(f => (f.Position, Kind: 0, f.Id, f.Name))
            .Concat(Notes.Where(n => n.FolderId == parent).Select(n => (n.Position, Kind: 1, n.Id, Name: n.Title)))
            .OrderBy(x => x.Position).ThenBy(x => x.Kind).ThenBy(x => x.Id.ToString(), StringComparer.Ordinal)
            .Select(x => x.Name));

    public FolderDto Folder(Guid id) => Folders.Single(f => f.Id == id);

    public NoteSummaryDto Note(Guid id) => Notes.Single(n => n.Id == id);
}

internal sealed record AttachmentDto(
    Guid Id, string FileName, string Kind, string ContentType, long SizeBytes, DateTimeOffset CreatedUtc, bool Referenced);

internal sealed record NoteDto(
    Guid Id,
    Guid? FolderId,
    string Title,
    JsonElement Content,
    int Position,
    string Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    AssociationDto ProjectAssociation,
    List<AttachmentDto> Attachments);

internal sealed record SavedDto(string Title, string Version, DateTimeOffset UpdatedUtc, AssociationDto ProjectAssociation);

internal sealed record MovedDto(Guid Id, int EffectiveChangedCount);

internal sealed record DeletionDto(int FolderCount, int NoteCount, int AttachmentCount, long AttachmentBytes);

internal sealed record PathDto(Guid Id, string Name);

internal sealed record HitDto(Guid Id, string Title, List<PathDto> FolderPath, string Snippet, DateTimeOffset UpdatedUtc);

/// <summary>Short forms of the note requests, each asserting that it succeeded, and some document builders.</summary>
internal static class NoteRequests
{
    public const string NotesPath = "/api/v1/notes";
    public const string FoldersPath = "/api/v1/note-folders";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static object Inherit => new { mode = "inherit" };

    public static object NoProject => new { mode = "none" };

    public static object ToProject(Guid id) => new { mode = "project", projectId = id };

    public static object Doc(params object[] blocks) => new { type = "doc", content = blocks };

    public static object Paragraph(string text) =>
        new { type = "paragraph", content = new object[] { new { type = "text", text } } };

    public static object Image(Guid attachment) => new { type = "image", attrs = new { attachmentId = attachment } };

    public static object FileBlock(Guid attachment) => new { type = "attachment", attrs = new { attachmentId = attachment } };

    public static async Task<FolderDto> CreateFolderAsync(
        this TestClient client, string name, Guid? parent = null, object? association = null) =>
        await (await client.PostAsync(FoldersPath, new { name, parentFolderId = parent, projectAssociation = association }))
            .ReadAsync<FolderDto>(HttpStatusCode.Created);

    public static async Task<NoteDto> CreateNoteAsync(
        this TestClient client, string title, Guid? folder = null, object? association = null) =>
        await (await client.PostAsync(NotesPath, new { title, folderId = folder, projectAssociation = association }))
            .ReadAsync<NoteDto>(HttpStatusCode.Created);

    public static async Task<NoteDto> GetNoteAsync(this TestClient client, Guid id) =>
        await (await client.GetAsync($"{NotesPath}/{id}")).ReadAsync<NoteDto>();

    public static async Task<TreeDto> TreeAsync(this TestClient client) =>
        await (await client.GetAsync($"{NotesPath}/tree")).ReadAsync<TreeDto>();

    public static Task<HttpResponseMessage> PutNoteAsync(
        this TestClient client, Guid id, string version, string title, object content, object? association = null) =>
        client.PutAsync($"{NotesPath}/{id}", new { title, content, projectAssociation = association, version });

    /// <summary>Saves a new body to a note as it is now, keeping its title.</summary>
    public static async Task<SavedDto> WriteAsync(this TestClient client, Guid id, params object[] blocks)
    {
        var note = await client.GetNoteAsync(id);
        var association = new { mode = note.ProjectAssociation.Mode, projectId = note.ProjectAssociation.ProjectId };
        return await (await client.PutNoteAsync(id, note.Version, note.Title, Doc(blocks), association)).ReadAsync<SavedDto>();
    }

    public static async Task<MovedDto> MoveFolderAsync(
        this TestClient client, Guid id, Guid? parent, int? position = null) =>
        await (await client.PostAsync($"{FoldersPath}/{id}/move", new { parentFolderId = parent, position }))
            .ReadAsync<MovedDto>();

    public static async Task<MovedDto> MoveNoteAsync(this TestClient client, Guid id, Guid? folder, int? position = null) =>
        await (await client.PostAsync($"{NotesPath}/{id}/move", new { folderId = folder, position })).ReadAsync<MovedDto>();

    public static async Task<PageDto<HitDto>> SearchAsync(this TestClient client, string search, string extra = "") =>
        await (await client.GetAsync($"{NotesPath}/search?q={Uri.EscapeDataString(search)}{extra}")).ReadAsync<PageDto<HitDto>>();

    public static MultipartFormDataContent FileForm(string fileName, byte[] data, string field = "file")
    {
        var part = new ByteArrayContent(data);
        // A type that the server must ignore.
        part.Headers.ContentType = new MediaTypeHeaderValue("application/x-claimed-by-the-browser");
        return new MultipartFormDataContent { { part, field, fileName } };
    }

    public static Task<HttpResponseMessage> UploadAsync(this TestClient client, Guid noteId, string fileName, byte[] data) =>
        client.SendAsync(HttpMethod.Post, $"{NotesPath}/{noteId}/attachments", FileForm(fileName, data));

    public static async Task<AttachmentDto> AttachAsync(this TestClient client, Guid noteId, string fileName, byte[] data) =>
        await (await client.UploadAsync(noteId, fileName, data)).ReadAsync<AttachmentDto>(HttpStatusCode.Created);

    public static async Task<byte[]> BytesAsync(this HttpResponseMessage response) =>
        await response.Content.ReadAsByteArrayAsync(Ct);

    public static byte[] Png(int size = 64) => Padded([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], size);

    public static byte[] Pdf(int size = 64) => Padded("%PDF-1.7\n"u8.ToArray(), size);

    private static byte[] Padded(byte[] start, int size)
    {
        var data = new byte[Math.Max(size, start.Length)];
        start.CopyTo(data, 0);
        return data;
    }
}
