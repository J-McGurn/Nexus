using System.Text;
using System.Text.Json;

namespace Nexus.Domain.Notes;

/// <summary>A document that passed the checks, with what was derived from it.</summary>
/// <param name="ImageIds">The attachments that images in the document show.</param>
/// <param name="FileIds">The attachments that attachment blocks in the document name.</param>
public sealed record NoteContent(string Json, string PlainText, IReadOnlySet<Guid> ImageIds, IReadOnlySet<Guid> FileIds)
{
    public IEnumerable<Guid> ReferencedIds => ImageIds.Concat(FileIds);
}

/// <summary>
/// Checks a note's document against the list of what the editor can produce. Anything else is refused: an unknown
/// node, mark, attribute or property, a value out of range, a link with another scheme than http, https or mailto, or
/// a document that is too large or too deep. Unknown things are refused rather than ignored, so that nothing
/// unexpected is ever stored. The document is data: it is never turned into HTML on the server.
/// </summary>
public static class NoteContentDocument
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxDepth = 30;
    public const int MaxNodes = 20_000;
    public const int MaxTableColumns = 10;
    public const int MaxTableRows = 50;
    public const int MaxLinkLength = 2048;
    public const int MaxAltLength = 200;

    /// <summary>Each level of nodes is two levels of JSON, with a few more for a mark's attributes.</summary>
    public const int JsonMaxDepth = MaxDepth * 2 + 8;

    public const string Empty = """{"type":"doc","content":[{"type":"paragraph"}]}""";

    private const string Invalid = "The content is not a valid note document.";

    private static readonly string[] Alignments = ["left", "center", "right"];

    /// <summary>The text sizes the editor offers, in pixels.</summary>
    private static readonly int[] FontSizes = [12, 14, 16, 18, 20, 24, 28, 32, 40, 48];

    private static readonly string[] BlockTypes =
        ["paragraph", "heading", "bulletList", "orderedList", "taskList", "table", "image", "attachment"];

    private static readonly string[] InlineTypes = ["text", "hardBreak"];

    public static bool TryParse(string json, out NoteContent content, out string error)
    {
        ArgumentNullException.ThrowIfNull(json);
        content = null!;

        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            error = "The note is too large. Its content can be at most 1 MB.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = JsonMaxDepth });
            var walk = new Walk();
            walk.Node(document.RootElement, ["doc"], 1);
            content = new NoteContent(json, walk.Text.ToString().TrimEnd('\n'), walk.ImageIds, walk.FileIds);
            error = string.Empty;
            return true;
        }
        catch (RefusedException refused)
        {
            error = refused.Message;
            return false;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            // Not JSON, nested too deeply, or text that is not valid Unicode.
            error = Invalid;
            return false;
        }
    }

    private sealed class RefusedException(string message) : Exception(message);

    private sealed class Walk
    {
        private int _nodes;

        public StringBuilder Text { get; } = new();

        public HashSet<Guid> ImageIds { get; } = [];

        public HashSet<Guid> FileIds { get; } = [];

        // The recursion is bounded by MaxDepth.
        public void Node(JsonElement node, string[] allowed, int depth)
        {
            if (depth > MaxDepth)
            {
                throw new RefusedException("The note is nested too deeply.");
            }

            if (++_nodes > MaxNodes)
            {
                throw new RefusedException("The note has too many parts.");
            }

            var properties = Properties(node);
            var type = RequiredString(properties, "type");
            if (!allowed.Contains(type))
            {
                throw new RefusedException("The note holds something that is not allowed there.");
            }

            foreach (var name in properties.Keys)
            {
                var known = name switch
                {
                    "type" => true,
                    "attrs" => true,
                    "content" => type is not ("text" or "hardBreak" or "image" or "attachment"),
                    "text" => type == "text",
                    "marks" => type is "text" or "hardBreak",
                    _ => false,
                };
                if (!known)
                {
                    throw new RefusedException(Invalid);
                }
            }

            var attrs = properties.TryGetValue("attrs", out var given) ? Properties(given) : [];
            var children = properties.TryGetValue("content", out var list) ? Items(list) : [];
            if (properties.TryGetValue("marks", out var marks))
            {
                Marks(marks);
            }

            switch (type)
            {
                case "doc":
                    Only(attrs);
                    Require(children.Count > 0);
                    Children(children, BlockTypes, depth);
                    break;
                case "paragraph":
                    Only(attrs, "textAlign");
                    Alignment(attrs, "textAlign");
                    Children(children, InlineTypes, depth);
                    EndLine();
                    break;
                case "heading":
                    Only(attrs, "textAlign", "level");
                    Alignment(attrs, "textAlign");
                    Require(attrs.TryGetValue("level", out var level) && IsInteger(level, 1, 3));
                    Children(children, InlineTypes, depth);
                    EndLine();
                    break;
                case "bulletList":
                    Only(attrs);
                    Require(children.Count > 0);
                    Children(children, ["listItem"], depth);
                    break;
                case "orderedList":
                    Only(attrs, "start", "type");
                    Require(!attrs.TryGetValue("start", out var start) || IsInteger(start, 0, 1_000_000));
                    OneOfOrNull(attrs, "type", ["1", "a", "A", "i", "I"]);
                    Require(children.Count > 0);
                    Children(children, ["listItem"], depth);
                    break;
                case "taskList":
                    Only(attrs);
                    Require(children.Count > 0);
                    Children(children, ["taskItem"], depth);
                    break;
                case "listItem":
                    Only(attrs);
                    Item(children, depth);
                    break;
                case "taskItem":
                    Only(attrs, "checked");
                    Require(!attrs.TryGetValue("checked", out var isChecked)
                        || isChecked.ValueKind is JsonValueKind.True or JsonValueKind.False);
                    Item(children, depth);
                    break;
                case "table":
                    Only(attrs);
                    Table(children, depth);
                    break;
                case "tableRow":
                    Only(attrs);
                    Require(children.Count > 0);
                    if (children.Count > MaxTableColumns)
                    {
                        throw new RefusedException($"A table can have at most {MaxTableColumns} columns.");
                    }

                    Children(children, ["tableCell", "tableHeader"], depth);
                    break;
                case "tableCell":
                case "tableHeader":
                    Cell(attrs);
                    Require(children.Count > 0);
                    Children(children, ["paragraph"], depth);
                    break;
                case "image":
                    Only(attrs, "attachmentId", "alt", "width");
                    ImageIds.Add(AttachmentId(attrs));
                    OptionalString(attrs, "alt", MaxAltLength);
                    Require(!attrs.TryGetValue("width", out var width)
                        || width.ValueKind == JsonValueKind.Null || IsInteger(width, 10, 100));
                    break;
                case "attachment":
                    Only(attrs, "attachmentId");
                    FileIds.Add(AttachmentId(attrs));
                    break;
                case "hardBreak":
                    Only(attrs);
                    Text.Append('\n');
                    break;
                case "text":
                    Only(attrs);
                    var text = RequiredString(properties, "text");
                    Require(text.Length > 0 && IsCleanText(text, allowLineBreaks: true));
                    Text.Append(text);
                    break;
            }
        }

        private void Children(List<JsonElement> children, string[] allowed, int depth)
        {
            foreach (var child in children)
            {
                Node(child, allowed, depth + 1);
            }
        }

        /// <summary>A list item starts with a paragraph, and may hold further blocks, such as a nested list.</summary>
        private void Item(List<JsonElement> children, int depth)
        {
            Require(children.Count > 0);
            Node(children[0], ["paragraph"], depth + 1);
            Children(children[1..], BlockTypes, depth);
        }

        private void Table(List<JsonElement> rows, int depth)
        {
            Require(rows.Count > 0);
            if (rows.Count > MaxTableRows)
            {
                throw new RefusedException($"A table can have at most {MaxTableRows} rows.");
            }

            Children(rows, ["tableRow"], depth);
        }

        /// <summary>Cells are never merged.</summary>
        private static void Cell(Dictionary<string, JsonElement> attrs)
        {
            Only(attrs, "colspan", "rowspan", "colwidth", "align");
            Require(!attrs.TryGetValue("colspan", out var colspan) || IsInteger(colspan, 1, 1));
            Require(!attrs.TryGetValue("rowspan", out var rowspan) || IsInteger(rowspan, 1, 1));
            Require(!attrs.TryGetValue("colwidth", out var colwidth) || colwidth.ValueKind == JsonValueKind.Null);
            Alignment(attrs, "align");
        }

        private static void Marks(JsonElement marks)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mark in Items(marks))
            {
                var properties = Properties(mark);
                var type = RequiredString(properties, "type");
                Require(seen.Add(type));
                Require(properties.Keys.All(name => name is "type" or "attrs"));
                var attrs = properties.TryGetValue("attrs", out var given) ? Properties(given) : [];

                switch (type)
                {
                    case "bold":
                    case "italic":
                    case "underline":
                    case "strike":
                        Only(attrs);
                        break;
                    case "link":
                        Link(attrs);
                        break;
                    case "fontSize":
                        Only(attrs, "size");
                        Require(attrs.TryGetValue("size", out var size)
                            && size.ValueKind == JsonValueKind.Number
                            && size.TryGetInt32(out var pixels)
                            && FontSizes.Contains(pixels));
                        break;
                    default:
                        throw new RefusedException("The note uses formatting that is not allowed.");
                }
            }
        }

        private static void Link(Dictionary<string, JsonElement> attrs)
        {
            Only(attrs, "href", "target", "rel", "class", "title");
            var href = RequiredString(attrs, "href");
            if (!IsAllowedLink(href))
            {
                throw new RefusedException("A link must start with http://, https:// or mailto:.");
            }

            OneOfOrNull(attrs, "target", ["_blank"]);
            OneOfOrNull(attrs, "rel", ["noopener noreferrer", "noopener noreferrer nofollow"]);
            Require(!attrs.TryGetValue("class", out var css) || css.ValueKind == JsonValueKind.Null);
            OptionalString(attrs, "title", 500);
        }

        private static bool IsAllowedLink(string href) =>
            href.Length <= MaxLinkLength
            && !href.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            && Uri.TryCreate(href, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" or "mailto"
            && href.StartsWith(uri.Scheme + ":", StringComparison.OrdinalIgnoreCase);

        private void EndLine() => Text.Append('\n');

        private static Guid AttachmentId(Dictionary<string, JsonElement> attrs)
        {
            var value = RequiredString(attrs, "attachmentId");
            // One spelling only, so that the client can compare identifiers as text.
            Require(Guid.TryParseExact(value, "D", out var id) && value == id.ToString());
            return id;
        }

        private static Dictionary<string, JsonElement> Properties(JsonElement element)
        {
            Require(element.ValueKind == JsonValueKind.Object);
            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                // A repeated name would let what is checked differ from what the database keeps.
                Require(properties.TryAdd(property.Name, property.Value));
            }

            return properties;
        }

        private static List<JsonElement> Items(JsonElement element)
        {
            Require(element.ValueKind == JsonValueKind.Array);
            return [.. element.EnumerateArray()];
        }

        private static void Only(Dictionary<string, JsonElement> attrs, params string[] names) =>
            Require(attrs.Keys.All(names.Contains));

        private static string RequiredString(Dictionary<string, JsonElement> properties, string name)
        {
            Require(properties.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String);
            return value.GetString()!;
        }

        private static void OptionalString(Dictionary<string, JsonElement> attrs, string name, int maxLength)
        {
            if (!attrs.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return;
            }

            Require(value.ValueKind == JsonValueKind.String);
            var text = value.GetString()!;
            Require(text.Length <= maxLength && IsCleanText(text, allowLineBreaks: false));
        }

        private static void OneOfOrNull(Dictionary<string, JsonElement> attrs, string name, string[] allowed)
        {
            Require(!attrs.TryGetValue(name, out var value)
                || value.ValueKind == JsonValueKind.Null
                || (value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString())));
        }

        private static void Alignment(Dictionary<string, JsonElement> attrs, string name) =>
            OneOfOrNull(attrs, name, Alignments);

        private static bool IsInteger(JsonElement value, int minimum, int maximum) =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            && number >= minimum && number <= maximum;

        /// <summary>No control characters, which the database cannot all hold, and no half of a surrogate pair.</summary>
        private static bool IsCleanText(string text, bool allowLineBreaks)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    i++;
                }
                else if (char.IsSurrogate(c) || (c < ' ' && !(allowLineBreaks && c is '\n' or '\t')))
                {
                    return false;
                }
            }

            return true;
        }

        private static void Require(bool condition)
        {
            if (!condition)
            {
                throw new RefusedException(Invalid);
            }
        }
    }
}
