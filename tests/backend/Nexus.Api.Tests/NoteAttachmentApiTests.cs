using System.Net;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;
using static Nexus.Api.Tests.Support.NoteRequests;

namespace Nexus.Api.Tests;

/// <summary>Uploads, downloads, removal, limits and isolation of attachments.</summary>
public sealed class NoteAttachmentApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PathOf(Guid note, Guid attachment) => $"{NotesPath}/{note}/attachments/{attachment}";

    private static async Task<long> CountAsync(Guid owner) =>
        (long)(await Sql.ScalarAsync("""SELECT count(*) FROM "NoteAttachmentContents" WHERE "OwnerId" = $1""", owner))!;

    [Fact]
    public async Task A_file_is_stored_and_sent_back_to_be_saved_never_shown()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var data = Pdf(1000);

        var added = await client.AttachAsync(note.Id, "Plumber quote.pdf", data);

        Assert.Equal(("Plumber quote.pdf", "file", "application/pdf", 1000L, false),
            (added.FileName, added.Kind, added.ContentType, added.SizeBytes, added.Referenced));
        var response = await client.GetAsync(PathOf(note.Id, added.Id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(data, await response.BytesAsync());
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("Plumber", response.Content.Headers.ContentDisposition?.FileNameStar, StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("default-src 'none'; sandbox", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task An_image_is_sent_to_be_shown_unless_a_download_is_asked_for()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var added = await client.AttachAsync(note.Id, "sketch.png", Png());

        var shown = await client.GetAsync(PathOf(note.Id, added.Id));
        var downloaded = await client.GetAsync(PathOf(note.Id, added.Id) + "?download=true");

        Assert.Equal("image/png", shown.Content.Headers.ContentType?.MediaType);
        Assert.Null(shown.Content.Headers.ContentDisposition);
        Assert.Equal("nosniff", Assert.Single(shown.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
    }

    [Theory]
    [InlineData("page.html", "<script>alert(1)</script>")]
    [InlineData("vector.svg", "<svg onload='x'/>")]
    [InlineData("fake.png", "not an image")]
    [InlineData("tool.exe", "MZ")]
    [InlineData("empty.txt", "")]
    public async Task A_file_that_is_not_accepted_is_refused(string name, string content)
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        var response = await client.UploadAsync(note.Id, name, System.Text.Encoding.UTF8.GetBytes(content));

        Assert.Contains("file", (await response.ErrorsAsync()).Keys);
        Assert.Equal(0L, await CountAsync(userId));
    }

    [Fact]
    public async Task A_name_with_a_path_is_reduced_to_its_last_part()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        var added = await client.AttachAsync(note.Id, "../../secret/a.txt", "a"u8.ToArray());

        Assert.Equal("a.txt", added.FileName);
    }

    [Fact]
    public async Task Exactly_one_file_in_the_file_field_is_accepted()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var path = $"{NotesPath}/{note.Id}/attachments";

        var wrongField = await client.SendAsync(HttpMethod.Post, path, FileForm("a.pdf", Pdf(), "document"));
        var two = FileForm("a.pdf", Pdf());
        two.Add(new ByteArrayContent(Pdf()), "file", "b.pdf");
        var both = await client.SendAsync(HttpMethod.Post, path, two);
        var json = await client.PostAsync(path, new { file = "x" });
        var nothing = await client.SendAsync(HttpMethod.Post, path, new MultipartFormDataContent("edge"));

        foreach (var response in new[] { wrongField, both, json, nothing })
        {
            Assert.Contains("file", (await response.ErrorsAsync()).Keys);
        }

        Assert.Equal(0L, await CountAsync(userId));
    }

    [Fact]
    public async Task The_size_limits_of_images_and_files_apply()
    {
        const int Image = 10 * 1024 * 1024;
        const int File = 25 * 1024 * 1024;
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        await client.AttachAsync(note.Id, "largest.png", Png(Image));
        await client.AttachAsync(note.Id, "largest.pdf", Pdf(File));
        var image = await client.UploadAsync(note.Id, "larger.png", Png(Image + 1));
        var file = await client.UploadAsync(note.Id, "larger.pdf", Pdf(File + 1));

        foreach (var response in new[] { image, file })
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Contains("file_too_large", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(2L, await CountAsync(userId));
    }

    [Fact]
    public async Task The_account_has_a_quota_and_a_note_has_none_of_its_own()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        factory.Settings["Notes:Attachments:AccountQuotaBytes"] = "300";
        var (client, _) = await factory.NewUserAsync();
        var first = await client.CreateNoteAsync("One");
        var second = await client.CreateNoteAsync("Two");
        for (var i = 0; i < 2; i++)
        {
            await client.AttachAsync(first.Id, "a.pdf", Pdf(100));
        }

        await client.AttachAsync(second.Id, "a.pdf", Pdf(100));
        var over = await client.UploadAsync(second.Id, "b.pdf", Pdf(100));

        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Contains("attachment_quota_exceeded", await over.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Uploads_sent_together_cannot_pass_the_quota_between_them()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        factory.Settings["Notes:Attachments:AccountQuotaBytes"] = "250";
        var (client, userId) = await factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 12).Select(_ => client.UploadAsync(note.Id, "a.pdf", Pdf(100))));

        // There is room for two.
        var stored = await CountAsync(userId);
        Assert.InRange(stored, 1L, 2L);
        Assert.Equal(stored, responses.LongCount(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Uploads_are_limited_for_each_user_on_their_own()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString) { RelaxRateLimits = false };
        factory.Settings["RateLimiting:Upload:PermitLimit"] = "2";
        var (alice, _) = await factory.NewUserAsync();
        var (bob, _) = await factory.NewUserAsync();
        var note = await alice.CreateNoteAsync("Note");
        var other = await bob.CreateNoteAsync("Note");

        await alice.AttachAsync(note.Id, "a.pdf", Pdf());
        await alice.AttachAsync(note.Id, "a.pdf", Pdf());
        var third = await alice.UploadAsync(note.Id, "a.pdf", Pdf());

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
        await bob.AttachAsync(other.Id, "a.pdf", Pdf());
    }

    [Fact]
    public async Task Removing_an_attachment_deletes_the_stored_file()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var added = await client.AttachAsync(note.Id, "a.pdf", Pdf());

        var response = await client.DeleteAsync(PathOf(note.Id, added.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0L, await CountAsync(userId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(PathOf(note.Id, added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(PathOf(note.Id, added.Id))).StatusCode);
    }

    [Fact]
    public async Task A_document_refers_only_to_files_of_its_own_note()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var other = await client.CreateNoteAsync("Other");
        var image = await client.AttachAsync(note.Id, "a.png", Png());
        var file = await client.AttachAsync(note.Id, "a.pdf", Pdf());
        var elsewhere = await client.AttachAsync(other.Id, "b.png", Png());

        foreach (var content in new[]
        {
            Doc(Image(elsewhere.Id)),
            Doc(Image(file.Id)),
            Doc(FileBlock(Guid.CreateVersion7())),
        })
        {
            var response = await client.PutNoteAsync(note.Id, note.Version, "Note", content);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("attachment_missing", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        await client.WriteAsync(note.Id, Image(image.Id), FileBlock(file.Id));
        Assert.All((await client.GetNoteAsync(note.Id)).Attachments, a => Assert.True(a.Referenced));
    }

    [Fact]
    public async Task A_file_dropped_from_the_document_is_kept_for_the_grace_period_and_then_deleted()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        var image = await client.AttachAsync(note.Id, "a.png", Png());
        await client.WriteAsync(note.Id, Image(image.Id));

        // Dropped by an edit: still there, so that the edit can be undone.
        await client.WriteAsync(note.Id, Paragraph("gone"));
        Assert.False(Assert.Single((await client.GetNoteAsync(note.Id)).Attachments).Referenced);
        _factory.Clock.Advance(TimeSpan.FromHours(23));
        await client.WriteAsync(note.Id, Image(image.Id));
        _factory.Clock.Advance(TimeSpan.FromDays(2));
        await client.WriteAsync(note.Id, Image(image.Id), Paragraph("kept, however old"));
        Assert.Equal(1L, await CountAsync(userId));

        await client.WriteAsync(note.Id, Paragraph("gone again"));
        _factory.Clock.Advance(TimeSpan.FromHours(25));
        await client.WriteAsync(note.Id, Paragraph("a later save"));
        Assert.Equal(0L, await CountAsync(userId));
    }

    [Fact]
    public async Task Another_users_attachments_cannot_be_added_read_or_removed()
    {
        var (alice, aliceId) = await _factory.NewUserAsync();
        var (bob, bobId) = await _factory.NewUserAsync();
        var note = await alice.CreateNoteAsync("Alice");
        var added = await alice.AttachAsync(note.Id, "a.png", Png());
        var mine = await bob.CreateNoteAsync("Bob");

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(PathOf(note.Id, added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(PathOf(mine.Id, added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync(PathOf(note.Id, added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync(PathOf(mine.Id, added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.UploadAsync(note.Id, "b.png", Png())).StatusCode);
        var borrowed = await bob.PutNoteAsync(mine.Id, mine.Version, "Bob", Doc(Image(added.Id)));
        Assert.Equal(HttpStatusCode.Conflict, borrowed.StatusCode);

        using var anonymous = _factory.CreateTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(PathOf(note.Id, added.Id))).StatusCode);
        Assert.Equal((1L, 0L), (await CountAsync(aliceId), await CountAsync(bobId)));
    }

    [Fact]
    public async Task An_upload_needs_the_antiforgery_token()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        var response = await client.SendAsync(
            HttpMethod.Post, $"{NotesPath}/{note.Id}/attachments", FileForm("a.pdf", Pdf()), TokenMode.None);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("antiforgery_token_invalid", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(0L, await CountAsync(userId));
    }
}
