using Microsoft.EntityFrameworkCore;
using Nexus.Api.Tests.Support;
using Nexus.Application.Ownership;
using Nexus.Infrastructure.Identity;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>
/// The persistence layer's ownership rules, without the API: the query filter is one
/// layer, and the save-time checks hold even where the filter does not apply.
/// </summary>
public sealed class OwnershipDataLayerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NexusDbContext Context(Guid? userId)
    {
        var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(TestDatabase.ConnectionString);
        TestDatabase.ConfigureModel(options);
        return new NexusDbContext(options.Options, new FixedCurrentUser(userId));
    }

    private static async Task<Guid> NewUserAsync()
    {
        await using var db = Context(null);
        var id = Guid.CreateVersion7();
        var email = TestClient.NewEmail();
        db.Users.Add(new NexusUser
        {
            Id = id,
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        });
        await db.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task<Guid> NoteOfAsync(Guid owner, string text)
    {
        await using var db = Context(owner);
        var note = new TestNote { Id = Guid.CreateVersion7(), Text = text };
        db.Add(note);
        await db.SaveChangesAsync(Ct);
        return note.Id;
    }

    [Fact]
    public async Task The_query_filter_limits_reads_to_the_current_user_and_nothing_to_an_anonymous_context()
    {
        var a = await NewUserAsync();
        var b = await NewUserAsync();
        var noteId = await NoteOfAsync(a, "a's");

        await using (var asA = Context(a))
        {
            Assert.Contains(await asA.Set<TestNote>().ToListAsync(Ct), n => n.Id == noteId);
        }

        await using (var asB = Context(b))
        {
            Assert.DoesNotContain(await asB.Set<TestNote>().ToListAsync(Ct), n => n.Id == noteId);
            Assert.Null(await asB.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == noteId, Ct));
            Assert.Null(await asB.Set<TestNote>().FindAsync([noteId], Ct));
        }

        await using var anonymous = Context(null);
        Assert.Empty(await anonymous.Set<TestNote>().Where(n => n.Id == noteId).ToListAsync(Ct));
        Assert.Equal(0, await anonymous.Set<TestNote>().CountAsync(Ct));
    }

    [Fact]
    public async Task The_filter_is_what_hides_the_record_which_is_proved_by_ignoring_it()
    {
        var a = await NewUserAsync();
        var b = await NewUserAsync();
        var noteId = await NoteOfAsync(a, "a's");

        await using var asB = Context(b);

        // IgnoreQueryFilters is used here only to prove that the filter exists. The source-scanning architecture
        // test forbids it anywhere in the application.
        Assert.NotNull(await asB.Set<TestNote>().IgnoreQueryFilters().SingleOrDefaultAsync(n => n.Id == noteId, Ct));
        Assert.Null(await asB.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == noteId, Ct));
    }

    [Fact]
    public async Task Adding_a_record_with_an_empty_owner_assigns_the_current_user()
    {
        var a = await NewUserAsync();
        await using var db = Context(a);
        var note = new TestNote { Id = Guid.CreateVersion7(), Text = "x" };

        db.Add(note);
        await db.SaveChangesAsync(Ct);

        Assert.Equal(a, note.OwnerId);
    }

    [Fact]
    public async Task Adding_a_record_owned_by_someone_else_fails_and_saves_nothing()
    {
        var a = await NewUserAsync();
        var b = await NewUserAsync();
        await using var db = Context(b);
        var note = new TestNote { Id = Guid.CreateVersion7(), OwnerId = a, Text = "forged" };

        db.Add(note);

        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        await using var check = Context(a);
        Assert.Null(await check.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == note.Id, Ct));
    }

    [Fact]
    public async Task Adding_a_record_without_an_authenticated_user_fails()
    {
        await using var db = Context(null);
        db.Add(new TestNote { Id = Guid.CreateVersion7(), Text = "x" });

        await Assert.ThrowsAsync<NoCurrentUserException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Changing_the_owner_of_a_tracked_record_fails_when_saved()
    {
        var a = await NewUserAsync();
        var b = await NewUserAsync();
        var id = await NoteOfAsync(a, "a's");
        await using var db = Context(a);
        var note = await db.Set<TestNote>().SingleAsync(n => n.Id == id, Ct);

        note.OwnerId = b;

        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        await using var check = Context(a);
        Assert.Equal(a, (await check.Set<TestNote>().SingleAsync(n => n.Id == id, Ct)).OwnerId);
    }

    [Fact]
    public async Task Changing_the_key_of_a_tracked_record_fails()
    {
        var a = await NewUserAsync();
        var id = await NoteOfAsync(a, "a's");
        await using var db = Context(a);
        var note = await db.Set<TestNote>().SingleAsync(n => n.Id == id, Ct);

        note.Id = Guid.CreateVersion7();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Updating_or_deleting_a_record_of_another_user_that_was_attached_by_hand_fails()
    {
        var a = await NewUserAsync();
        var b = await NewUserAsync();
        var id = await NoteOfAsync(a, "a's");

        await using (var update = Context(b))
        {
            // The filter never loaded it, so the code attaches it by identifier, which is what a bug or an attacker would do.
            var note = new TestNote { Id = id, OwnerId = a, Text = "forged" };
            update.Attach(note);
            update.Entry(note).Property(n => n.Text).IsModified = true;

            await Assert.ThrowsAsync<OwnershipViolationException>(() => update.SaveChangesAsync(Ct));
        }

        await using (var delete = Context(b))
        {
            var note = new TestNote { Id = id, OwnerId = a };
            delete.Attach(note);
            delete.Remove(note);

            await Assert.ThrowsAsync<OwnershipViolationException>(() => delete.SaveChangesAsync(Ct));
        }

        await using var check = Context(a);
        Assert.Equal("a's", (await check.Set<TestNote>().SingleAsync(n => n.Id == id, Ct)).Text);
    }

    [Fact]
    public async Task An_anonymous_context_cannot_update_or_delete_an_owned_record()
    {
        var a = await NewUserAsync();
        var id = await NoteOfAsync(a, "a's");
        await using var db = Context(null);
        var note = new TestNote { Id = id, OwnerId = a };
        db.Attach(note);
        db.Remove(note);

        await Assert.ThrowsAsync<NoCurrentUserException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Removing_a_user_removes_their_owned_records()
    {
        var a = await NewUserAsync();
        var id = await NoteOfAsync(a, "a's");

        await using (var admin = Context(null))
        {
            await admin.Users.Where(u => u.Id == a).ExecuteDeleteAsync(Ct);
        }

        await using var check = Context(a);
        Assert.Null(await check.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == id, Ct));
        Assert.Equal(0, await check.UserPreferences.CountAsync(Ct));
    }
}
