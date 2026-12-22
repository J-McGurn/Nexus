using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;
using static Nexus.Api.Tests.Support.NoteRequests;

namespace Nexus.Api.Tests;

/// <summary>Folders, notes, moves, deletion, saving, search and project associations over real HTTP and a real database.</summary>
public sealed class NoteApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static async Task<long> CountAsync(string table, Guid owner) =>
        (long)(await Sql.ScalarAsync($"""SELECT count(*) FROM "{table}" WHERE "OwnerId" = $1""", owner))!;

    [Fact]
    public async Task Folders_and_notes_share_one_order_and_new_items_go_to_the_end()
    {
        var (client, _) = await _factory.NewUserAsync();
        var reading = await client.CreateNoteAsync("Reading list");
        var work = await client.CreateFolderAsync("  Work  ");
        var ideas = await client.CreateNoteAsync("Ideas");
        var inside = await client.CreateNoteAsync("Retro", work.Id);
        var sub = await client.CreateFolderAsync("Website", work.Id);

        var tree = await client.TreeAsync();

        Assert.Equal("Reading list, Work, Ideas", tree.Under(null));
        Assert.Equal("Retro, Website", tree.Under(work.Id));
        Assert.Equal("Work", tree.Folder(work.Id).Name);
        Assert.Equal((0, 1, 2), (tree.Note(reading.Id).Position, tree.Folder(work.Id).Position, tree.Note(ideas.Id).Position));
        Assert.Equal("""{"type": "doc", "content": [{"type": "paragraph"}]}""", await Sql.ScalarAsync(
            """SELECT "Content"::text FROM "Notes" WHERE "Id" = $1""", inside.Id));
        Assert.Equal("Website", tree.Folder(sub.Id).Name);

        // The tree carries no content.
        var raw = await (await client.GetAsync($"{NotesPath}/tree")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"content\"", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_names_and_titles_are_allowed()
    {
        var (client, _) = await _factory.NewUserAsync();
        var first = await client.CreateFolderAsync("Same");
        await client.CreateFolderAsync("Same");
        await client.CreateNoteAsync("Same", first.Id);
        await client.CreateNoteAsync("Same", first.Id);

        var tree = await client.TreeAsync();

        Assert.Equal("Same, Same", tree.Under(null));
        Assert.Equal("Same, Same", tree.Under(first.Id));
    }

    [Theory]
    [InlineData("""{"title":"  "}""", "title")]
    [InlineData("""{"title":"a\u0000b"}""", "title")]
    [InlineData("""{"title":"ok","projectAssociation":{"mode":"Project"}}""", "projectAssociation.mode")]
    [InlineData("""{"title":"ok","projectAssociation":{"mode":"project"}}""", "projectAssociation.projectId")]
    [InlineData("""{"title":"ok","projectAssociation":{"mode":"none","projectId":"0199f0f0-0000-7000-8000-000000000000"}}""", "projectAssociation.projectId")]
    public async Task An_invalid_value_is_a_400_keyed_by_the_field(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.PostAsync(NotesPath, JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Contains(field, (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Names_and_titles_have_a_maximum_length()
    {
        var (client, _) = await _factory.NewUserAsync();

        Assert.Contains("name", (await (await client.PostAsync(FoldersPath, new { name = new string('a', 121) })).ErrorsAsync()).Keys);
        Assert.Contains("title", (await (await client.PostAsync(NotesPath, new { title = new string('a', 201) })).ErrorsAsync()).Keys);
        await client.CreateFolderAsync(new string('a', 120));
        await client.CreateNoteAsync(new string('a', 200));
    }

    [Fact]
    public async Task Renaming_a_folder_needs_the_current_version_and_changes_nothing_inside()
    {
        var (client, _) = await _factory.NewUserAsync();
        var folder = await client.CreateFolderAsync("Old");
        var note = await client.CreateNoteAsync("Inside", folder.Id);

        var renamed = await (await client.PutAsync($"{FoldersPath}/{folder.Id}", new { name = "New", version = folder.Version }))
            .ReadAsync<FolderDto>();

        Assert.Equal("New", renamed.Name);
        Assert.NotEqual(folder.Version, renamed.Version);
        var tree = await client.TreeAsync();
        Assert.Equal(note.Version, tree.Note(note.Id).Version);

        var stale = await client.PutAsync($"{FoldersPath}/{folder.Id}", new { name = "Later", version = folder.Version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("concurrency_conflict", await stale.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Items_move_between_parents_and_positions_and_to_the_root()
    {
        var (client, _) = await _factory.NewUserAsync();
        var work = await client.CreateFolderAsync("Work");
        var home = await client.CreateFolderAsync("Home");
        var a = await client.CreateNoteAsync("A", work.Id);
        var b = await client.CreateNoteAsync("B", work.Id);
        var c = await client.CreateNoteAsync("C", work.Id);

        await client.MoveNoteAsync(c.Id, work.Id, 0);
        Assert.Equal("C, A, B", (await client.TreeAsync()).Under(work.Id));

        await client.MoveNoteAsync(c.Id, work.Id, 2);
        Assert.Equal("A, B, C", (await client.TreeAsync()).Under(work.Id));

        // A folder between notes, and a note moved to the root and above the folders.
        await client.MoveFolderAsync(home.Id, work.Id, 1);
        Assert.Equal("A, Home, B, C", (await client.TreeAsync()).Under(work.Id));
        await client.MoveNoteAsync(b.Id, null, 0);
        var tree = await client.TreeAsync();
        Assert.Equal("B, Work", tree.Under(null));
        Assert.Equal("A, Home, C", tree.Under(work.Id));

        // No position means the end. The content and title are untouched.
        await client.MoveNoteAsync(a.Id, home.Id);
        await client.MoveFolderAsync(home.Id, null);
        tree = await client.TreeAsync();
        Assert.Equal("B, Work, Home", tree.Under(null));
        Assert.Equal("A", tree.Under(home.Id));
    }

    [Fact]
    public async Task A_move_outside_the_list_or_into_a_missing_folder_changes_nothing()
    {
        var (client, _) = await _factory.NewUserAsync();
        var folder = await client.CreateFolderAsync("Folder");
        var note = await client.CreateNoteAsync("Note");

        var outside = await client.PostAsync($"{NotesPath}/{note.Id}/move", new { folderId = folder.Id, position = 1 });
        Assert.Contains("position", (await outside.ErrorsAsync()).Keys);
        var negative = await client.PostAsync($"{NotesPath}/{note.Id}/move", new { folderId = folder.Id, position = -1 });
        Assert.Contains("position", (await negative.ErrorsAsync()).Keys);
        var missing = await client.PostAsync($"{NotesPath}/{note.Id}/move", new { folderId = Guid.CreateVersion7() });
        Assert.Contains("folderId", (await missing.ErrorsAsync()).Keys);

        Assert.Equal("Folder, Note", (await client.TreeAsync()).Under(null));
    }

    [Fact]
    public async Task A_folder_cannot_be_moved_into_itself_or_into_one_inside_it()
    {
        var (client, _) = await _factory.NewUserAsync();
        var top = await client.CreateFolderAsync("Top");
        var middle = await client.CreateFolderAsync("Middle", top.Id);
        var bottom = await client.CreateFolderAsync("Bottom", middle.Id);

        foreach (var target in new[] { top.Id, middle.Id, bottom.Id })
        {
            var response = await client.PostAsync($"{FoldersPath}/{top.Id}/move", new { parentFolderId = target });
            Assert.Contains("parentFolderId", (await response.ErrorsAsync()).Keys);
        }

        var tree = await client.TreeAsync();
        Assert.Null(tree.Folder(top.Id).ParentFolderId);
    }

    [Fact]
    public async Task Two_moves_at_the_same_time_can_never_make_a_cycle()
    {
        var (client, userId) = await _factory.NewUserAsync();
        for (var round = 0; round < 8; round++)
        {
            var a = await client.CreateFolderAsync($"A{round}");
            var b = await client.CreateFolderAsync($"B{round}");
            await client.EnsureTokenAsync();

            var responses = await Task.WhenAll(
                client.PostAsync($"{FoldersPath}/{a.Id}/move", new { parentFolderId = b.Id }),
                client.PostAsync($"{FoldersPath}/{b.Id}/move", new { parentFolderId = a.Id }));

            // One succeeds. The other is refused, and never both.
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.All(responses, r => Assert.True(
                r.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        }

        Assert.Equal(0L, await Sql.ScalarAsync(
            """
            SELECT count(*) FROM "NoteFolders" f JOIN "NoteFolders" p ON f."ParentFolderId" = p."Id"
            WHERE p."ParentFolderId" = f."Id" AND f."OwnerId" = $1
            """, userId));
    }

    [Fact]
    public async Task Deleting_a_folder_deletes_everything_inside_it_and_only_that()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var keep = await client.CreateNoteAsync("Keep");
        var top = await client.CreateFolderAsync("Top");
        var parent = top.Id;
        for (var depth = 0; depth < 30; depth++)
        {
            parent = (await client.CreateFolderAsync($"Level {depth}", parent)).Id;
        }

        var deep = await client.CreateNoteAsync("Deep", parent);
        var shallow = await client.CreateNoteAsync("Shallow", top.Id);
        await client.AttachAsync(deep.Id, "a.png", Png(100));
        await client.AttachAsync(shallow.Id, "b.pdf", Pdf(200));
        await client.AttachAsync(keep.Id, "c.pdf", Pdf(50));

        var summary = await (await client.GetAsync($"{FoldersPath}/{top.Id}/deletion-summary")).ReadAsync<DeletionDto>();
        Assert.Equal(new DeletionDto(30, 2, 2, 300), summary);
        Assert.Equal(3L, await CountAsync("Notes", userId));

        var deleted = await (await client.DeleteAsync($"{FoldersPath}/{top.Id}")).ReadAsync<DeletionDto>();

        Assert.Equal(summary, deleted);
        Assert.Equal(0L, await CountAsync("NoteFolders", userId));
        Assert.Equal(1L, await CountAsync("Notes", userId));
        Assert.Equal(1L, await CountAsync("NoteAttachments", userId));
        Assert.Equal(1L, await CountAsync("NoteAttachmentContents", userId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{NotesPath}/{deep.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{FoldersPath}/{top.Id}")).StatusCode);
    }

    [Fact]
    public async Task Deleting_a_note_deletes_its_attachments()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        await client.AttachAsync(note.Id, "a.pdf", Pdf());

        var response = await client.DeleteAsync($"{NotesPath}/{note.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0L, await CountAsync("NoteAttachments", userId));
        Assert.Equal(0L, await CountAsync("NoteAttachmentContents", userId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{NotesPath}/{note.Id}")).StatusCode);
    }

    [Fact]
    public async Task Saving_replaces_the_title_and_content_and_derives_the_text()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Draft");
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));

        var saved = await (await client.PutNoteAsync(
            note.Id, note.Version, "  Final  ", Doc(Paragraph("Hello"), Paragraph("world")))).ReadAsync<SavedDto>();

        Assert.Equal("Final", saved.Title);
        Assert.NotEqual(note.Version, saved.Version);
        Assert.True(saved.UpdatedUtc > note.UpdatedUtc);
        var read = await client.GetNoteAsync(note.Id);
        Assert.Equal(saved.Version, read.Version);
        Assert.Equal(note.CreatedUtc, read.CreatedUtc);
        Assert.Equal("Hello", read.Content.GetProperty("content")[0].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("Hello\nworld", await Sql.ScalarAsync("""SELECT "PlainText" FROM "Notes" WHERE "Id" = $1""", note.Id));

        // Saving the same again changes neither the version nor the instant, although the database reorders the keys.
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var again = await (await client.PutNoteAsync(
            note.Id, saved.Version, "Final", Doc(Paragraph("Hello"), Paragraph("world")))).ReadAsync<SavedDto>();
        Assert.Equal((saved.Version, saved.UpdatedUtc), (again.Version, again.UpdatedUtc));
    }

    [Fact]
    public async Task A_stale_save_is_refused_and_overwrites_nothing()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        await (await client.PutNoteAsync(note.Id, note.Version, "First", Doc(Paragraph("first")))).ReadAsync<SavedDto>();

        var stale = await client.PutNoteAsync(note.Id, note.Version, "Second", Doc(Paragraph("second")));

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("concurrency_conflict", await stale.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal("First", (await client.GetNoteAsync(note.Id)).Title);
    }

    [Fact]
    public async Task Of_two_saves_from_the_same_version_one_wins()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");
        await client.EnsureTokenAsync();

        var responses = await Task.WhenAll(
            client.PutNoteAsync(note.Id, note.Version, "One", Doc(Paragraph("one"))),
            client.PutNoteAsync(note.Id, note.Version, "Two", Doc(Paragraph("two"))));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
    }

    [Theory]
    [InlineData("""{"title":"t","version":"1"}""", "content")]
    [InlineData("""{"title":"t","content":null,"version":"1"}""", "content")]
    [InlineData("""{"title":"t","content":{"type":"doc","content":[{"type":"iframe"}]},"version":"1"}""", "content")]
    [InlineData("""{"title":"","content":{"type":"doc","content":[{"type":"paragraph"}]},"version":"1"}""", "title")]
    [InlineData("""{"title":"t","content":{"type":"doc","content":[{"type":"paragraph"}]}}""", "version")]
    public async Task An_invalid_save_is_a_400_and_changes_nothing(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Note");

        var response = await client.PutAsync($"{NotesPath}/{note.Id}", JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Contains(field, (await response.ErrorsAsync()).Keys);
        Assert.Equal(note.Version, (await client.GetNoteAsync(note.Id)).Version);
    }

    [Fact]
    public async Task A_deeply_nested_document_within_the_limit_can_be_saved_and_read()
    {
        var (client, _) = await _factory.NewUserAsync();
        var note = await client.CreateNoteAsync("Lists");
        var block = Paragraph("bottom");
        for (var level = 0; level < 12; level++)
        {
            block = new { type = "bulletList", content = new object[] { new { type = "listItem", content = new[] { Paragraph("level"), block } } } };
        }

        await (await client.PutNoteAsync(note.Id, note.Version, "Lists", Doc(block))).ReadAsync<SavedDto>();

        var body = await (await client.GetAsync($"{NotesPath}/{note.Id}")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("bottom", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_matches_part_of_a_title_or_text_in_any_folder_and_ignores_case()
    {
        var (client, _) = await _factory.NewUserAsync();
        var work = await client.CreateFolderAsync("Pipeline folder");
        var web = await client.CreateFolderAsync("Website", work.Id);
        var retro = await client.CreateNoteAsync("Sprint retro", web.Id);
        await client.WriteAsync(retro.Id, Paragraph(new string('x', 200) + " The PIPELINE ran end to end. " + new string('y', 200)));
        var titled = await client.CreateNoteAsync("Pipeline reviews");
        await client.CreateNoteAsync("Unrelated");

        var page = await client.SearchAsync("  pipelin ");

        // Folder names are not searched. Results are in title order, each with where it is.
        Assert.Equal([titled.Id, retro.Id], page.Items.Select(h => h.Id));
        Assert.Equal(2, page.TotalCount);
        Assert.Empty(page.Items[0].FolderPath);
        Assert.Equal(["Pipeline folder", "Website"], page.Items[1].FolderPath.Select(f => f.Name));
        var snippet = page.Items[1].Snippet;
        Assert.StartsWith("…", snippet, StringComparison.Ordinal);
        Assert.EndsWith("…", snippet, StringComparison.Ordinal);
        Assert.Contains("PIPELINE ran", snippet, StringComparison.Ordinal);
        Assert.True(snippet.Length <= 170);

        var second = await client.SearchAsync("pipelin", "&pageSize=1&page=2");
        Assert.Equal(retro.Id, Assert.Single(second.Items).Id);
        Assert.Empty((await client.SearchAsync("   ")).Items);
    }

    [Fact]
    public async Task Wildcards_in_the_search_text_are_taken_literally()
    {
        var (client, _) = await _factory.NewUserAsync();
        await client.CreateNoteAsync("100% done");
        await client.CreateNoteAsync("100 done");
        await client.CreateNoteAsync("a_b");
        await client.CreateNoteAsync("axb");
        await client.CreateNoteAsync("back\\slash");

        Assert.Equal("100% done", Assert.Single((await client.SearchAsync("0%")).Items).Title);
        Assert.Equal("a_b", Assert.Single((await client.SearchAsync("a_b")).Items).Title);
        Assert.Equal("back\\slash", Assert.Single((await client.SearchAsync("k\\s")).Items).Title);
    }

    [Theory]
    [InlineData("q=" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "q")]
    [InlineData("q=a%00", "q")]
    [InlineData("q=a&pageSize=201", "pageSize")]
    [InlineData("q=a&page=0", "page")]
    public async Task A_bad_search_is_a_400(string query, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{NotesPath}/search?{query}");

        Assert.Contains(field, (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task A_folders_project_is_inherited_overridden_and_restored()
    {
        var (client, _) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Website redesign");
        var home = await client.CreateProjectAsync("Home renovation");
        var work = await client.CreateFolderAsync("Work", association: ToProject(web.Id));
        var design = await client.CreateFolderAsync("Design", work.Id);
        var inherits = await client.CreateNoteAsync("Inherits", design.Id);
        var overrides = await client.CreateNoteAsync("Overrides", design.Id, ToProject(home.Id));
        var none = await client.CreateNoteAsync("None", design.Id, NoProject);
        var atRoot = await client.CreateNoteAsync("Root");

        var tree = await client.TreeAsync();

        var effective = tree.Note(inherits.Id).ProjectAssociation.Effective;
        Assert.Equal((web.Id, "inherited", work.Id, "Work"), (effective.ProjectId, effective.Source, effective.SourceFolderId, effective.SourceFolderName));
        Assert.Equal((home.Id, "explicit"), (tree.Note(overrides.Id).ProjectAssociation.Effective.ProjectId, tree.Note(overrides.Id).ProjectAssociation.Effective.Source));
        Assert.Equal("none", tree.Note(none.Id).ProjectAssociation.Mode);
        Assert.Null(tree.Note(none.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Null(tree.Note(atRoot.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Equal(web.Id, tree.Folder(design.Id).ProjectAssociation.Effective.ProjectId);

        // Removing the override restores inheritance.
        var note = await client.GetNoteAsync(overrides.Id);
        var saved = await (await client.PutNoteAsync(note.Id, note.Version, note.Title, Doc(Paragraph("x")), Inherit)).ReadAsync<SavedDto>();
        Assert.Equal((web.Id, "inherited"), (saved.ProjectAssociation.Effective.ProjectId, saved.ProjectAssociation.Effective.Source));

        // Changing the folder's project changes what inherits, with no write to it.
        var folder = (await client.TreeAsync()).Folder(work.Id);
        await (await client.PutAsync($"{FoldersPath}/{work.Id}", new { name = "Work", projectAssociation = ToProject(home.Id), version = folder.Version }))
            .ReadAsync<FolderDto>();
        var after = await client.TreeAsync();
        Assert.Equal(home.Id, after.Note(inherits.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Equal(tree.Note(inherits.Id).Version, after.Note(inherits.Id).Version);
    }

    [Fact]
    public async Task A_move_keeps_explicit_states_and_counts_what_changed_project()
    {
        var (client, _) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Website redesign");
        var home = await client.CreateProjectAsync("Home renovation");
        var work = await client.CreateFolderAsync("Work", association: ToProject(web.Id));
        var house = await client.CreateFolderAsync("House", association: ToProject(home.Id));
        var moving = await client.CreateFolderAsync("Moving", work.Id);
        var child = await client.CreateFolderAsync("Child", moving.Id);
        var inherits = await client.CreateNoteAsync("Inherits", child.Id);
        var explicitNote = await client.CreateNoteAsync("Explicit", child.Id, ToProject(web.Id));
        var none = await client.CreateNoteAsync("None", child.Id, NoProject);

        var moved = await client.MoveFolderAsync(moving.Id, house.Id);

        // The folder, its child folder and the inheriting note.
        Assert.Equal(3, moved.EffectiveChangedCount);
        var tree = await client.TreeAsync();
        Assert.Equal(home.Id, tree.Note(inherits.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Equal(web.Id, tree.Note(explicitNote.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Equal("none", tree.Note(none.Id).ProjectAssociation.Mode);
        Assert.Equal(1, (await client.MoveNoteAsync(inherits.Id, null)).EffectiveChangedCount);
        Assert.Equal(0, (await client.MoveNoteAsync(explicitNote.Id, null)).EffectiveChangedCount);
    }

    [Fact]
    public async Task Deleting_a_project_sets_its_associations_to_none_and_keeps_everything_else()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var web = await client.CreateProjectAsync("Website redesign");
        var other = await client.CreateProjectAsync("Other");
        var outer = await client.CreateFolderAsync("Outer", association: ToProject(other.Id));
        var folder = await client.CreateFolderAsync("Folder", outer.Id, ToProject(web.Id));
        var inherits = await client.CreateNoteAsync("Inherits", folder.Id);
        var named = await client.CreateNoteAsync("Named", null, ToProject(web.Id));
        await client.WriteAsync(named.Id, Paragraph("still here"));
        await client.AttachAsync(named.Id, "a.pdf", Pdf());
        var before = await client.GetNoteAsync(named.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{ProjectsPath}/{web.Id}")).StatusCode);

        var tree = await client.TreeAsync();
        // The explicit association is now "none", so it does not fall back to the folder above.
        Assert.Equal("none", tree.Folder(folder.Id).ProjectAssociation.Mode);
        Assert.Null(tree.Note(inherits.Id).ProjectAssociation.Effective.ProjectId);
        Assert.Equal("none", tree.Note(named.Id).ProjectAssociation.Mode);
        Assert.Equal(other.Id, tree.Folder(outer.Id).ProjectAssociation.ProjectId);
        var after = await client.GetNoteAsync(named.Id);
        Assert.Equal((before.Title, before.Content.ToString(), before.UpdatedUtc), (after.Title, after.Content.ToString(), after.UpdatedUtc));
        Assert.Single(after.Attachments);
        Assert.Equal(1L, await CountAsync("NoteAttachmentContents", userId));
    }

    [Fact]
    public async Task Another_users_folders_and_notes_are_not_found_and_cannot_be_referred_to()
    {
        var (alice, aliceId) = await _factory.NewUserAsync();
        var (bob, bobId) = await _factory.NewUserAsync();
        var project = await alice.CreateProjectAsync("Alice project");
        var folder = await alice.CreateFolderAsync("Alice folder");
        var note = await alice.CreateNoteAsync("Alice secret", folder.Id);
        var mine = await bob.CreateNoteAsync("Bob note");
        var myFolder = await bob.CreateFolderAsync("Bob folder");

        Assert.DoesNotContain((await bob.TreeAsync()).Folders, f => f.Id == folder.Id);
        Assert.DoesNotContain((await bob.TreeAsync()).Notes, n => n.Id == note.Id);
        Assert.Empty((await bob.SearchAsync("secret")).Items);

        foreach (var response in new[]
        {
            await bob.GetAsync($"{NotesPath}/{note.Id}"),
            await bob.PutNoteAsync(note.Id, note.Version, "Taken", Doc(Paragraph("x"))),
            await bob.PostAsync($"{NotesPath}/{note.Id}/move", new { folderId = myFolder.Id }),
            await bob.DeleteAsync($"{NotesPath}/{note.Id}"),
            await bob.PutAsync($"{FoldersPath}/{folder.Id}", new { name = "Taken", version = folder.Version }),
            await bob.PostAsync($"{FoldersPath}/{folder.Id}/move", new { parentFolderId = myFolder.Id }),
            await bob.GetAsync($"{FoldersPath}/{folder.Id}/deletion-summary"),
            await bob.DeleteAsync($"{FoldersPath}/{folder.Id}"),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // Each body reference to another user's record answers as a reference to nothing.
        var missing = Guid.CreateVersion7();
        await SameAnswer(id => bob.PostAsync(FoldersPath, new { name = "x", parentFolderId = id }), folder.Id, missing);
        await SameAnswer(id => bob.PostAsync(NotesPath, new { title = "x", folderId = id }), folder.Id, missing);
        await SameAnswer(id => bob.PostAsync($"{NotesPath}/{mine.Id}/move", new { folderId = id }), folder.Id, missing);
        await SameAnswer(id => bob.PostAsync($"{FoldersPath}/{myFolder.Id}/move", new { parentFolderId = id }), folder.Id, missing);
        await SameAnswer(id => bob.PostAsync(NotesPath, new { title = "x", projectAssociation = ToProject(id) }), project.Id, missing);
        await SameAnswer(id => bob.PostAsync(FoldersPath, new { name = "x", projectAssociation = ToProject(id) }), project.Id, missing);
        await SameAnswer(
            id => bob.PutNoteAsync(mine.Id, mine.Version, "x", Doc(Paragraph("x")), ToProject(id)), project.Id, missing);
        await SameAnswer(
            id => bob.PutAsync($"{FoldersPath}/{myFolder.Id}", new { name = "x", projectAssociation = ToProject(id), version = myFolder.Version }),
            project.Id, missing);

        Assert.Equal("Alice secret", (await alice.GetNoteAsync(note.Id)).Title);
        Assert.Equal((1L, 1L), (await CountAsync("Notes", aliceId), await CountAsync("NoteFolders", aliceId)));
        Assert.Equal((1L, 1L), (await CountAsync("Notes", bobId), await CountAsync("NoteFolders", bobId)));

        static async Task SameAnswer(Func<Guid, Task<HttpResponseMessage>> send, Guid foreign, Guid missing)
        {
            var toForeign = await send(foreign);
            var toMissing = await send(missing);
            Assert.Equal(HttpStatusCode.BadRequest, toForeign.StatusCode);
            Assert.Equal(await toMissing.NormalisedBodyAsync(), await toForeign.NormalisedBodyAsync());
        }
    }

    [Fact]
    public async Task The_database_refuses_a_link_between_two_users_records()
    {
        var (alice, _) = await _factory.NewUserAsync();
        var (bob, _) = await _factory.NewUserAsync();
        var folder = await alice.CreateFolderAsync("Alice");
        var project = await alice.CreateProjectAsync("Alice project");
        var note = await bob.CreateNoteAsync("Bob");

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            Sql.ExecuteAsync("""UPDATE "Notes" SET "FolderId" = $1 WHERE "Id" = $2""", folder.Id, note.Id));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => Sql.ExecuteAsync(
            """UPDATE "Notes" SET "ProjectMode" = 'Project', "ProjectId" = $1 WHERE "Id" = $2""", project.Id, note.Id));
    }

    [Fact]
    public async Task Titles_names_content_file_names_and_search_text_are_never_logged()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)),
        };
        var (client, _) = await factory.NewUserAsync();

        var folder = await client.CreateFolderAsync("zebra-folder");
        var note = await client.CreateNoteAsync("zebra-title", folder.Id);
        await client.WriteAsync(note.Id, Paragraph("zebra-content"));
        var attachment = await client.AttachAsync(note.Id, "zebra-file.txt", "zebra-bytes"u8.ToArray());
        await client.SearchAsync("zebra-search");
        await client.GetAsync($"{NotesPath}/{note.Id}/attachments/{attachment.Id}");
        await client.DeleteAsync($"{NotesPath}/{note.Id}/attachments/{attachment.Id}");
        await client.MoveNoteAsync(note.Id, null);
        await client.DeleteAsync($"{NotesPath}/{note.Id}");
        await client.DeleteAsync($"{FoldersPath}/{folder.Id}");

        var text = string.Join('\n', logs.Entries.Select(e =>
            $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));

        Assert.Contains($"Note {note.Id} created.", text, StringComparison.Ordinal);
        Assert.Contains($"Note {note.Id} saved.", text, StringComparison.Ordinal);
        Assert.Contains($"Note folder {folder.Id} deleted", text, StringComparison.Ordinal);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
    }
}
