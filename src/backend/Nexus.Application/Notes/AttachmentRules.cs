using System.IO.Compression;
using System.Text;
using Nexus.Domain.Notes;

namespace Nexus.Application.Notes;

/// <summary>The limits on attachments. The configuration can change them (<c>Notes:Attachments</c>).</summary>
public sealed class NoteAttachmentOptions
{
    public const string SectionName = "Notes:Attachments";

    public long MaxImageBytes { get; set; } = 10 * 1024 * 1024;

    public long MaxFileBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>All the attachments of one account together. There is no limit for one note.</summary>
    public long AccountQuotaBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>How long a file that the saved document no longer refers to is kept, so that an edit can be undone.</summary>
    public int UnreferencedGraceHours { get; set; } = 24;
}

/// <summary>What a file turned out to be.</summary>
public sealed record AttachmentType(NoteAttachmentKind Kind, string ContentType);

/// <summary>
/// Which files are accepted. The extension must be on the list, and the content must be what the extension says: the
/// browser's content type is never trusted or read.
/// </summary>
public static class AttachmentRules
{
    public const string AcceptedTypes = "PNG, JPEG, GIF, WebP, PDF, DOCX, XLSX, PPTX, TXT, CSV and MD";

    public const string FileTooLargeCode = "file_too_large";
    public const string QuotaExceededCode = "attachment_quota_exceeded";

    private const int MaxZipEntries = 10_000;

    /// <summary>
    /// The last part of a name, without control characters or characters that are not valid in a file name, at most
    /// <see cref="NoteAttachment.FileNameMaxLength"/> long with its extension kept. The name is only ever shown and
    /// sent back with a download: no file is written under it.
    /// </summary>
    public static string SanitiseFileName(string? fileName)
    {
        var name = fileName ?? string.Empty;
        var slash = name.LastIndexOfAny(['/', '\\']);
        name = name[(slash + 1)..];

        var builder = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                builder.Append(c).Append(name[++i]);
            }
            // Formatting characters include the ones that reverse the reading order and disguise an extension.
            else if (!char.IsSurrogate(c) && !char.IsControl(c)
                && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format
                && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*'))
            {
                builder.Append(c);
            }
        }

        name = builder.ToString().Trim().Trim('.').Trim();
        if (name.Length <= NoteAttachment.FileNameMaxLength)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length > 16)
        {
            extension = string.Empty;
        }

        var stem = name[..(NoteAttachment.FileNameMaxLength - extension.Length)];
        if (char.IsHighSurrogate(stem[^1]))
        {
            stem = stem[..^1];
        }

        return stem + extension;
    }

    /// <summary>The type of the file, or null when it is not one of the accepted types or does not match its name.</summary>
    public static AttachmentType? Identify(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            return null;
        }

        var bytes = data.AsSpan();
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" when bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
                => new(NoteAttachmentKind.Image, "image/png"),
            ".jpg" or ".jpeg" when bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
                => new(NoteAttachmentKind.Image, "image/jpeg"),
            ".gif" when bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)
                => new(NoteAttachmentKind.Image, "image/gif"),
            ".webp" when bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)
                => new(NoteAttachmentKind.Image, "image/webp"),
            ".pdf" when bytes.StartsWith("%PDF-"u8)
                => new(NoteAttachmentKind.File, "application/pdf"),
            ".docx" when IsOfficeDocument(data, "word/document.xml")
                => new(NoteAttachmentKind.File, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ".xlsx" when IsOfficeDocument(data, "xl/workbook.xml")
                => new(NoteAttachmentKind.File, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ".pptx" when IsOfficeDocument(data, "ppt/presentation.xml")
                => new(NoteAttachmentKind.File, "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            ".txt" when IsText(bytes) => new(NoteAttachmentKind.File, "text/plain"),
            ".csv" when IsText(bytes) => new(NoteAttachmentKind.File, "text/csv"),
            ".md" when IsText(bytes) => new(NoteAttachmentKind.File, "text/markdown"),
            _ => null,
        };
    }

    /// <summary>
    /// An Office file is a ZIP container with certain parts. Only the list of parts is read, so nothing is
    /// decompressed. A container that holds macros is refused.
    /// </summary>
    private static bool IsOfficeDocument(byte[] data, string mainPart)
    {
        if (!data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]))
        {
            return false;
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(data, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxZipEntries)
            {
                return false;
            }

            var names = archive.Entries.Select(entry => entry.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return names.Contains("[Content_Types].xml")
                && names.Contains(mainPart)
                && !names.Any(name => name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Text holds no control characters except those of layout. UTF-16 is recognised by its byte order mark.</summary>
    private static bool IsText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return bytes.Length % 2 == 0;
        }

        foreach (var b in bytes)
        {
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0C or 0x0D))
            {
                return false;
            }
        }

        return true;
    }
}
