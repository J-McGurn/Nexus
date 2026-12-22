using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;

namespace Nexus.Api.Tests;

/// <summary>The rules of notes that need no database: documents, inheritance, the tree and files.</summary>
public sealed class NoteRulesTests
{
    private static string Doc(params string[] blocks) => $$"""{"type":"doc","content":[{{string.Join(',', blocks)}}]}""";

    private static string Text(string text, string marks = "") =>
        $$"""{"type":"text","text":{{JsonSerializer.Serialize(text)}}{{(marks.Length == 0 ? "" : $",\"marks\":[{marks}]")}}}""";

    private static string Paragraph(params string[] inline) =>
        $$"""{"type":"paragraph","attrs":{"textAlign":null},"content":[{{string.Join(',', inline)}}]}""";

    private static string Link(string href) =>
        Doc(Paragraph(Text("link", $$$"""{"type":"link","attrs":{"href":{{{JsonSerializer.Serialize(href)}}},"target":"_blank","rel":"noopener noreferrer nofollow","class":null,"title":null}}""")));

    [Fact]
    public void Everything_the_editor_offers_is_accepted_and_its_text_derived()
    {
        var image = Guid.CreateVersion7();
        var file = Guid.CreateVersion7();
        var json = Doc(
            $$"""{"type":"heading","attrs":{"textAlign":"center","level":2},"content":[{{Text("Plan")}}]}""",
            Paragraph(
                Text("bold ", """{"type":"bold"},{"type":"italic"},{"type":"underline"},{"type":"strike"},{"type":"fontSize","attrs":{"size":24}}"""),
                """{"type":"hardBreak"}""",
                Text("after")),
            $$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{Paragraph(Text("one"))}},{"type":"orderedList","attrs":{"start":3,"type":null},"content":[{"type":"listItem","content":[{{Paragraph(Text("nested"))}}]}]}]}]}""",
            $$"""{"type":"taskList","content":[{"type":"taskItem","attrs":{"checked":true},"content":[{{Paragraph(Text("done"))}}]}]}""",
            $$"""{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableHeader","attrs":{"colspan":1,"rowspan":1,"colwidth":null,"align":null},"content":[{{Paragraph(Text("Head"))}}]}]},{"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"paragraph"}]}]}]}""",
            $$$"""{"type":"image","attrs":{"attachmentId":"{{{image}}}","alt":"A sketch","width":40}}""",
            $$$"""{"type":"attachment","attrs":{"attachmentId":"{{{file}}}"}}""");

        Assert.True(NoteContentDocument.TryParse(json, out var content, out var error), error);

        Assert.Equal("Plan\nbold \nafter\none\nnested\ndone\nHead", content.PlainText);
        Assert.Equal([image], content.ImageIds);
        Assert.Equal([file], content.FileIds);
        Assert.True(NoteContentDocument.TryParse(NoteContentDocument.Empty, out var empty, out _));
        Assert.Equal(string.Empty, empty.PlainText);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"type":"paragraph"}""")]
    [InlineData("""{"type":"doc","content":[]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"script"}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"text","text":"loose"}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","attrs":{"onclick":"x"}}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","extra":1}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","type":"paragraph"}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"heading","attrs":{"level":4}}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","attrs":{"textAlign":"justify"}}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":""}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a\u0000b"}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"code"}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"bold"},{"type":"bold"}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"fontSize","attrs":{"size":17}}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"fontSize","attrs":{"size":"24"}}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"fontSize"}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"image","attrs":{"src":"https://example.test/x.png"}}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"image","attrs":{"attachmentId":"not-an-id"}}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableCell","attrs":{"colspan":2},"content":[{"type":"paragraph"}]}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"table"}]}]}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"bulletList","content":[{"type":"paragraph"}]}]}""")]
    [InlineData("""{"type":"doc","content":[{"type":"listItem","content":[{"type":"paragraph"}]}]}""")]
    [InlineData("not json")]
    public void Anything_else_is_refused(string json)
    {
        Assert.False(NoteContentDocument.TryParse(json, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData("https://example.test/path?q=1")]
    [InlineData("http://example.test")]
    [InlineData("mailto:ada@example.test")]
    public void A_web_or_mail_link_is_accepted(string href) =>
        Assert.True(NoteContentDocument.TryParse(Link(href), out _, out _));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData(" https://example.test")]
    [InlineData("data:text/html,<script>")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/relative")]
    [InlineData("//example.test")]
    [InlineData("vbscript:x")]
    public void Any_other_link_is_refused(string href) =>
        Assert.False(NoteContentDocument.TryParse(Link(href), out _, out _));

    [Fact]
    public void Size_depth_count_and_table_limits_apply()
    {
        Assert.False(NoteContentDocument.TryParse(
            Doc(Paragraph(Text(new string('a', NoteContentDocument.MaxBytes)))), out _, out var tooLarge));
        Assert.Contains("1 MB", tooLarge, StringComparison.Ordinal);

        var nested = Paragraph(Text("deep"));
        for (var i = 0; i < 40; i++)
        {
            nested = $$"""{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph"},{{nested}}]}]}""";
        }

        Assert.False(NoteContentDocument.TryParse(Doc(nested), out _, out _));

        Assert.False(NoteContentDocument.TryParse(
            Doc([.. Enumerable.Repeat("""{"type":"paragraph"}""", NoteContentDocument.MaxNodes)]), out _, out _));

        const string Cell = """{"type":"tableCell","content":[{"type":"paragraph"}]}""";
        static string Table(int rows, int columns) =>
            $$"""{"type":"table","content":[{{string.Join(',', Enumerable.Repeat($$"""{"type":"tableRow","content":[{{string.Join(',', Enumerable.Repeat(Cell, columns))}}]}""", rows))}}]}""";

        Assert.True(NoteContentDocument.TryParse(Doc(Table(50, 10)), out _, out _));
        Assert.False(NoteContentDocument.TryParse(Doc(Table(51, 1)), out _, out _));
        Assert.False(NoteContentDocument.TryParse(Doc(Table(1, 11)), out _, out _));
    }

    [Fact]
    public void The_nearest_explicit_state_above_an_item_decides_its_project()
    {
        var a = Guid.CreateVersion7();
        var b = Guid.CreateVersion7();
        var work = new FolderNode(Guid.CreateVersion7(), null, ProjectAssociation.To(a));
        var design = new FolderNode(Guid.CreateVersion7(), work.Id, ProjectAssociation.Inherit);
        var deep = new FolderNode(Guid.CreateVersion7(), design.Id, ProjectAssociation.Inherit);
        var archive = new FolderNode(Guid.CreateVersion7(), work.Id, ProjectAssociation.None);
        var loose = new FolderNode(Guid.CreateVersion7(), null, ProjectAssociation.Inherit);

        // The order of the folders does not matter.
        var folders = EffectiveProjectResolver.ResolveFolders([deep, archive, loose, design, work]);

        Assert.Equal(new EffectiveProject(a, EffectiveProjectSource.Explicit, null), folders[work.Id]);
        Assert.Equal(new EffectiveProject(a, EffectiveProjectSource.Inherited, work.Id), folders[deep.Id]);
        Assert.Equal(EffectiveProject.None, folders[archive.Id]);
        Assert.Equal(EffectiveProject.None, folders[loose.Id]);
        Assert.Equal(b, EffectiveProjectResolver.Resolve(ProjectAssociation.To(b), design.Id, folders).ProjectId);
        Assert.Null(EffectiveProjectResolver.Resolve(ProjectAssociation.None, design.Id, folders).ProjectId);
        Assert.Null(EffectiveProjectResolver.Resolve(ProjectAssociation.Inherit, archive.Id, folders).ProjectId);
        Assert.Null(EffectiveProjectResolver.Resolve(ProjectAssociation.Inherit, null, folders).ProjectId);
    }

    [Fact]
    public void A_very_deep_tree_is_walked_without_recursion()
    {
        var folders = new List<FolderNode> { new(Guid.CreateVersion7(), null, ProjectAssociation.To(Guid.CreateVersion7())) };
        for (var i = 0; i < 20_000; i++)
        {
            folders.Add(new FolderNode(Guid.CreateVersion7(), folders[^1].Id, ProjectAssociation.Inherit));
        }

        var parents = folders.ToDictionary(f => f.Id, f => f.ParentFolderId);

        Assert.NotNull(EffectiveProjectResolver.ResolveFolders(folders)[folders[^1].Id].ProjectId);
        Assert.Equal(folders.Count, NoteTreeRules.Subtree(folders[0].Id, parents).Count);
        Assert.True(NoteTreeRules.IsSameOrInside(folders[^1].Id, folders[0].Id, parents));
        Assert.True(NoteTreeRules.IsSameOrInside(folders[0].Id, folders[0].Id, parents));
        Assert.False(NoteTreeRules.IsSameOrInside(folders[0].Id, folders[^1].Id, parents));
    }

    [Fact]
    public void A_project_is_named_exactly_when_the_state_is_project()
    {
        Assert.Equal(ProjectAssociation.Inherit, ProjectAssociation.Of(ProjectAssociationMode.Inherit, null));
        Assert.Throws<ArgumentException>(() => ProjectAssociation.Of(ProjectAssociationMode.Project, null));
        Assert.Throws<ArgumentException>(() => ProjectAssociation.Of(ProjectAssociationMode.None, Guid.CreateVersion7()));
        Assert.Throws<ArgumentException>(() => ProjectAssociation.To(Guid.Empty));
    }

    [Theory]
    [InlineData("photo.PNG", "89504E470D0A1A0A00", "image/png")]
    [InlineData("photo.jpeg", "FFD8FFE000", "image/jpeg")]
    [InlineData("anim.gif", "474946383961", "image/gif")]
    [InlineData("photo.webp", "524946460000000057454250", "image/webp")]
    [InlineData("paper.pdf", "255044462D312E37", "application/pdf")]
    [InlineData("list.csv", "612C620A312C32", "text/csv")]
    [InlineData("notes.md", "232048690A", "text/markdown")]
    [InlineData("a.txt", "FFFE680069000A00", "text/plain")]
    public void An_accepted_file_is_recognised_by_its_content(string name, string hex, string contentType) =>
        Assert.Equal(contentType, AttachmentRules.Identify(name, Convert.FromHexString(hex))?.ContentType);

    [Theory]
    [InlineData("photo.png", "FFD8FFE000")]
    [InlineData("paper.pdf", "4D5A900003")]
    [InlineData("vector.svg", "3C7376672F3E")]
    [InlineData("page.html", "3C68746D6C3E")]
    [InlineData("tool.exe", "4D5A900003")]
    [InlineData("binary.txt", "4D5A000003")]
    [InlineData("archive.zip", "504B0304")]
    [InlineData("legacy.doc", "D0CF11E0A1B11AE1")]
    [InlineData("noextension", "255044462D")]
    [InlineData("empty.txt", "")]
    public void Anything_else_is_not(string name, string hex) =>
        Assert.Null(AttachmentRules.Identify(name, Convert.FromHexString(hex)));

    [Fact]
    public void An_Office_file_needs_its_parts_and_no_macros()
    {
        static byte[] Zip(params string[] parts)
        {
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var part in parts)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(part).Open(), Encoding.UTF8);
                    writer.Write("x");
                }
            }

            return stream.ToArray();
        }

        var word = Zip("[Content_Types].xml", "word/document.xml");

        Assert.NotNull(AttachmentRules.Identify("letter.docx", word));
        Assert.Null(AttachmentRules.Identify("sheet.xlsx", word));
        Assert.NotNull(AttachmentRules.Identify("sheet.xlsx", Zip("[Content_Types].xml", "xl/workbook.xml")));
        Assert.NotNull(AttachmentRules.Identify("deck.pptx", Zip("[Content_Types].xml", "ppt/presentation.xml")));
        Assert.Null(AttachmentRules.Identify("macro.docx", Zip("[Content_Types].xml", "word/document.xml", "word/vbaProject.bin")));
        Assert.Null(AttachmentRules.Identify("plain.docx", Zip("readme.txt")));
        Assert.Null(AttachmentRules.Identify("broken.docx", [0x50, 0x4B, 0x03, 0x04, 1, 2, 3]));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\ada\\report.pdf", "report.pdf")]
    [InlineData("  spaced.txt. ", "spaced.txt")]
    [InlineData("a\r\n\"b\".txt", "ab.txt")]
    [InlineData("invoice\u202Efdp.exe", "invoicefdp.exe")]
    [InlineData("..", "")]
    public void A_file_name_is_reduced_to_a_safe_name(string given, string expected) =>
        Assert.Equal(expected, AttachmentRules.SanitiseFileName(given));

    [Fact]
    public void A_long_file_name_keeps_its_extension()
    {
        var name = AttachmentRules.SanitiseFileName(new string('a', 400) + ".pdf");

        Assert.Equal(NoteAttachment.FileNameMaxLength, name.Length);
        Assert.EndsWith(".pdf", name, StringComparison.Ordinal);
    }
}
