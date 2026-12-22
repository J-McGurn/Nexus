using Microsoft.EntityFrameworkCore;
using Nexus.Api.Tests.Support;
using Nexus.Application.Common;
using static Nexus.Api.Tests.Support.ModuleRequests;
using static Nexus.Api.Tests.Support.NoteRequests;

namespace Nexus.Api.Tests;

/// <summary>Project deletion as it reaches notes: all or nothing, and only through the Notes module.</summary>
public sealed class NoteDataTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<long> AssociatedAsync(Guid projectId) =>
        (long)(await Sql.ScalarAsync(
            """
            SELECT (SELECT count(*) FROM "Notes" WHERE "ProjectId" = $1)
                 + (SELECT count(*) FROM "NoteFolders" WHERE "ProjectId" = $1)
            """,
            projectId))!;

    private async Task<(Guid Owner, Guid Project)> AssociatedNotesAsync()
    {
        var (client, owner) = await _factory.NewUserAsync();
        var project = await client.CreateProjectAsync("Project");
        await client.CreateFolderAsync("Folder", association: ToProject(project.Id));
        await client.CreateNoteAsync("Note", association: ToProject(project.Id));
        return (owner, project.Id);
    }

    [Fact]
    public async Task If_the_project_cannot_be_deleted_notes_and_folders_stay_associated()
    {
        var (owner, project) = await AssociatedNotesAsync();
        var failure = new BeforeCommandInterceptor(
            "DELETE FROM \"Projects\"", () => throw new InvalidOperationException("Simulated failure."));
        await using var db = DataLayer.Context(owner, options => options.AddInterceptors(failure));

        await Assert.ThrowsAsync<InvalidOperationException>(() => DataLayer.ProjectService(db, owner).DeleteAsync(project, Ct));

        Assert.Equal(2, await AssociatedAsync(project));
    }

    [Fact]
    public async Task Associations_are_cleared_only_inside_a_transaction_and_only_for_the_caller()
    {
        var (owner, project) = await AssociatedNotesAsync();
        var other = await DataLayer.NewUserAsync();
        await using var mine = DataLayer.Context(owner);
        await using var theirs = DataLayer.Context(other);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => DataLayer.NoteService(mine, owner).ClearProjectAssociationsAsync(project, Ct));
        await using (var transaction = await theirs.Database.BeginTransactionAsync(Ct))
        {
            await DataLayer.NoteService(theirs, other).ClearProjectAssociationsAsync(project, Ct);
            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(2, await AssociatedAsync(project));
    }

    [Fact]
    public async Task The_database_refuses_to_delete_a_project_that_notes_still_name()
    {
        var (_, project) = await AssociatedNotesAsync();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => Sql.ExecuteAsync("""DELETE FROM "Projects" WHERE "Id" = $1""", project));
    }
}
