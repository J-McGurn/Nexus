using Microsoft.EntityFrameworkCore;
using Npgsql;
using Nexus.Api.Tests.Support;
using Nexus.Application.Ownership;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Tests;

/// <summary>Projects and tasks at the data layer: ownership, the concurrency token and the database's own checks.</summary>
public sealed class ModuleDataLayerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TaskItem NewTask(Guid owner) =>
        TaskItem.Create(owner, null, "Task", null, TaskPriority.None, null, DateTimeOffset.UtcNow);

    [Fact]
    public async Task The_filter_hides_another_users_projects_and_tasks()
    {
        var a = await DataLayer.NewUserAsync();
        var b = await DataLayer.NewUserAsync();
        var project = await DataLayer.ProjectOfAsync(a);
        var task = await DataLayer.TaskOfAsync(a, project);
        await using var asB = DataLayer.Context(b);

        Assert.Null(await asB.Projects.SingleOrDefaultAsync(p => p.Id == project, Ct));
        Assert.Null(await asB.Tasks.SingleOrDefaultAsync(t => t.Id == task, Ct));
        Assert.Null(await asB.Tasks.FindAsync([task], Ct));
    }

    [Fact]
    public async Task A_record_cannot_be_added_for_another_user_or_given_to_one()
    {
        var a = await DataLayer.NewUserAsync();
        var b = await DataLayer.NewUserAsync();
        await using var db = DataLayer.Context(b);

        db.Projects.Add(Project.Create(a, "Forged", null, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        db.Tasks.Add(NewTask(a));
        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        var task = NewTask(b);
        db.Tasks.Add(task);
        await db.SaveChangesAsync(Ct);
        // The owner is part of the key that names the project, so EF refuses to change it at once.
        Assert.ThrowsAny<InvalidOperationException>(() =>
        {
            db.Entry(task).Property(t => t.OwnerId).CurrentValue = a;
            db.SaveChanges();
        });
    }

    [Fact]
    public async Task The_concurrency_token_changes_with_a_real_change_only_and_a_stale_one_is_refused()
    {
        var owner = await DataLayer.NewUserAsync();
        var projectId = await DataLayer.ProjectOfAsync(owner);
        await using var db = DataLayer.Context(owner);
        var project = await db.Projects.SingleAsync(p => p.Id == projectId, Ct);
        var token = db.Entry(project).Property<uint>("xmin");
        var first = token.CurrentValue;

        project.Update(project.Name, project.Description, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(first, token.CurrentValue);

        project.Update("Changed", null, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.NotEqual(first, token.CurrentValue);

        token.OriginalValue = first;
        project.Update("Again", null, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task A_tasks_token_behaves_the_same_way()
    {
        var owner = await DataLayer.NewUserAsync();
        var taskId = await DataLayer.TaskOfAsync(owner);
        await using var db = DataLayer.Context(owner);
        var task = await db.Tasks.SingleAsync(t => t.Id == taskId, Ct);
        var token = db.Entry(task).Property<uint>("xmin");
        var first = token.CurrentValue;

        Assert.False(task.Reopen(DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(first, token.CurrentValue);

        task.Complete(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.NotEqual(first, token.CurrentValue);

        token.OriginalValue = first;
        task.Reopen(DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData("\"Status\" = 'Deleted'", "CK_Projects_Status")]
    [InlineData("\"Name\" = '   '", "CK_Projects_Name_NotBlank")]
    [InlineData("\"Status\" = 'Archived'", "CK_Projects_ArchivedUtc_Status")]
    [InlineData("\"ArchivedUtc\" = now()", "CK_Projects_ArchivedUtc_Status")]
    public async Task The_database_refuses_an_invalid_project(string assignment, string constraint)
    {
        var project = await DataLayer.ProjectOfAsync(await DataLayer.NewUserAsync());

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => Sql.ExecuteAsync($"""UPDATE "Projects" SET {assignment} WHERE "Id" = $1""", project));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Theory]
    [InlineData("\"Status\" = 'Archived'", "CK_Tasks_Status")]
    [InlineData("\"Title\" = '  '", "CK_Tasks_Title_NotBlank")]
    [InlineData("\"Status\" = 'Completed'", "CK_Tasks_CompletedUtc_Status")]
    [InlineData("\"CompletedUtc\" = now()", "CK_Tasks_CompletedUtc_Status")]
    [InlineData("\"Priority\" = 4", "CK_Tasks_Priority")]
    [InlineData("\"Priority\" = -1", "CK_Tasks_Priority")]
    [InlineData("\"DueDate\" = DATE '1999-12-31'", "CK_Tasks_DueDate_Range")]
    [InlineData("\"DueDate\" = DATE '2101-01-01'", "CK_Tasks_DueDate_Range")]
    public async Task The_database_refuses_an_invalid_task(string assignment, string constraint)
    {
        var task = await DataLayer.TaskOfAsync(await DataLayer.NewUserAsync());

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => Sql.ExecuteAsync($"""UPDATE "Tasks" SET {assignment} WHERE "Id" = $1""", task));

        // Status 'Archived' also breaks the completion rule, so either of the two checks may report first.
        Assert.Contains(refused.ConstraintName, new[] { constraint, "CK_Tasks_CompletedUtc_Status" });
    }

    [Fact]
    public async Task A_priority_is_stored_as_a_number_so_that_it_sorts_by_importance()
    {
        var owner = await DataLayer.NewUserAsync();
        await using var db = DataLayer.Context(owner);
        var task = TaskItem.Create(owner, null, "Task", null, TaskPriority.High, new DateOnly(2027, 5, 4), DateTimeOffset.UtcNow);
        db.Tasks.Add(task);
        await db.SaveChangesAsync(Ct);

        var row = Assert.Single(await Sql.QueryAsync("""SELECT "Priority", "DueDate"::text, "Status" FROM "Tasks" WHERE "Id" = $1""", task.Id));

        Assert.Equal([(short)3, "2027-05-04", "Open"], row);
    }
}
