using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>
/// Cross-user isolation through the API, using the test-only owned entity. Every test
/// acts as user B against records that belong to user A, then checks A's data in the database.
/// </summary>
public sealed class OwnershipApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Note(Guid Id, Guid OwnerId, string Text);

    private async Task<(TestClient Client, Guid UserId)> NewUserAsync()
    {
        var client = _factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();
        return (client, id);
    }

    private static async Task<Note> CreateAsync(TestClient client, string text)
    {
        var response = await client.PostAsync("/api/v1/test-notes", new { text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Note>(Ct))!;
    }

    /// <summary>Reads the row directly with SQL, so that the check does not depend on the filters under test.</summary>
    private static async Task<(Guid OwnerId, string Text)?> RowAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT "OwnerId", "Text" FROM "TestNotes" WHERE "Id" = @id""", connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        return await reader.ReadAsync(Ct) ? (reader.GetGuid(0), reader.GetString(1)) : null;
    }

    private static async Task<string> NormalisedBodyAsync(HttpResponseMessage response)
    {
        var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await response.Content.ReadAsStringAsync(Ct))!;
        body.Remove("traceId");
        return JsonSerializer.Serialize(body);
    }

    [Fact]
    public async Task The_owner_can_create_read_update_and_delete_a_record_and_it_is_assigned_to_them()
    {
        var (a, aId) = await NewUserAsync();
        using var _ = a;

        var created = await CreateAsync(a, "mine");
        Assert.Equal(aId, created.OwnerId);
        Assert.NotEqual(Guid.Empty, created.Id);

        Assert.Equal("mine", (await (await a.GetAsync($"/api/v1/test-notes/{created.Id}")).Content.ReadFromJsonAsync<Note>(Ct))!.Text);
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsync($"/api/v1/test-notes/{created.Id}", new { text = "changed" })).StatusCode);
        Assert.Equal("changed", (await RowAsync(created.Id))!.Value.Text);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/api/v1/test-notes/{created.Id}")).StatusCode);
        Assert.Null(await RowAsync(created.Id));
    }

    [Fact]
    public async Task Reading_another_users_record_is_404_and_identical_to_reading_a_record_that_does_not_exist()
    {
        var (a, aId) = await NewUserAsync();
        var (b, _) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var note = await CreateAsync(a, "secret");

        var others = await b.GetAsync($"/api/v1/test-notes/{note.Id}");
        var missing = await b.GetAsync($"/api/v1/test-notes/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, others.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await NormalisedBodyAsync(missing), await NormalisedBodyAsync(others));
        Assert.DoesNotContain("secret", await others.Content.ReadAsStringAsync(Ct));
        Assert.Equal((aId, "secret"), await RowAsync(note.Id));
    }

    [Fact]
    public async Task Listing_returns_only_the_callers_records()
    {
        var (a, _) = await NewUserAsync();
        var (b, bId) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        await CreateAsync(a, "a-note");
        var mine = await CreateAsync(b, "b-note");

        var list = await (await b.GetAsync("/api/v1/test-notes")).Content.ReadFromJsonAsync<List<Note>>(Ct);

        var only = Assert.Single(list!);
        Assert.Equal(mine.Id, only.Id);
        Assert.Equal(bId, only.OwnerId);
    }

    [Fact]
    public async Task Updating_another_users_record_is_404_and_leaves_it_unchanged()
    {
        var (a, aId) = await NewUserAsync();
        var (b, _) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var note = await CreateAsync(a, "original");

        var response = await b.PutAsync($"/api/v1/test-notes/{note.Id}", new { text = "hijacked" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal((aId, "original"), await RowAsync(note.Id));
    }

    [Fact]
    public async Task Deleting_another_users_record_is_404_and_leaves_it_in_place()
    {
        var (a, aId) = await NewUserAsync();
        var (b, _) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var note = await CreateAsync(a, "keep me");

        var response = await b.DeleteAsync($"/api/v1/test-notes/{note.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal((aId, "keep me"), await RowAsync(note.Id));
    }

    [Fact]
    public async Task An_owner_or_user_identifier_in_a_create_request_is_not_read()
    {
        var (a, aId) = await NewUserAsync();
        var (b, bId) = await NewUserAsync();
        using var _ = a;
        using var __ = b;

        var response = await b.PostAsync("/api/v1/test-notes", new { text = "x", ownerId = aId, userId = aId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<Note>(Ct))!;
        Assert.Equal(bId, created.OwnerId);
        Assert.Equal(bId, (await RowAsync(created.Id))!.Value.OwnerId);
    }

    [Fact]
    public async Task An_identifier_in_a_create_request_is_not_read_even_when_it_is_the_identifier_of_another_users_record()
    {
        var (a, aId) = await NewUserAsync();
        var (b, bId) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var theirs = await CreateAsync(a, "theirs");

        var response = await b.PostAsync("/api/v1/test-notes", new { text = "mine", id = theirs.Id });

        // No conflict, so nothing is revealed about the other record.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<Note>(Ct))!;
        Assert.NotEqual(theirs.Id, created.Id);
        Assert.Equal(bId, created.OwnerId);
        Assert.Equal((aId, "theirs"), await RowAsync(theirs.Id));
    }

    [Fact]
    public async Task An_identifier_in_an_update_request_is_not_read_and_the_route_decides_the_record()
    {
        var (a, aId) = await NewUserAsync();
        var (b, bId) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var theirs = await CreateAsync(a, "theirs");
        var mine = await CreateAsync(b, "mine");

        var response = await b.PutAsync($"/api/v1/test-notes/{mine.Id}", new { text = "updated", id = theirs.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mine.Id, (await response.Content.ReadFromJsonAsync<Note>(Ct))!.Id);
        Assert.Equal((bId, "updated"), await RowAsync(mine.Id));
        Assert.Equal((aId, "theirs"), await RowAsync(theirs.Id));
    }

    [Fact]
    public async Task An_owner_in_an_update_request_does_not_change_ownership()
    {
        var (a, aId) = await NewUserAsync();
        var (b, bId) = await NewUserAsync();
        using var _ = a;
        using var __ = b;
        var mine = await CreateAsync(b, "mine");

        var response = await b.PutAsync($"/api/v1/test-notes/{mine.Id}", new { text = "still mine", ownerId = aId, userId = aId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((bId, "still mine"), await RowAsync(mine.Id));
    }

    [Fact]
    public async Task Anonymous_requests_are_401_for_every_operation()
    {
        var (a, _) = await NewUserAsync();
        using var _ = a;
        var note = await CreateAsync(a, "private");
        using var anonymous = _factory.CreateTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/test-notes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/v1/test-notes/{note.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/v1/test-notes", new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync($"/api/v1/test-notes/{note.Id}", new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/v1/test-notes/{note.Id}")).StatusCode);
        Assert.Equal("private", (await RowAsync(note.Id))!.Value.Text);
    }

    [Fact]
    public async Task A_signed_out_session_cannot_reach_the_records_it_could_before()
    {
        var (a, _) = await NewUserAsync();
        using var _ = a;
        var note = await CreateAsync(a, "mine");

        await a.SignOutAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync($"/api/v1/test-notes/{note.Id}")).StatusCode);
    }
}
