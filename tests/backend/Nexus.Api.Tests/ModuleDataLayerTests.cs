using Microsoft.EntityFrameworkCore;
using Npgsql;
using Nexus.Api.Tests.Support;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;

namespace Nexus.Api.Tests;

/// <summary>Projects and tasks at the data layer: ownership, the concurrency token and the database's own checks.</summary>
public sealed class ModuleDataLayerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TaskItem NewTask(Guid owner) =>
        TaskItem.Create(owner, null, "TASK", 1000, "Task", null, TaskPriorities.Default, null, DateTimeOffset.UtcNow);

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

        db.Projects.Add(Project.Create(a, "Forged", null, "FOR", DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        db.Tasks.Add(NewTask(a));
        await Assert.ThrowsAsync<OwnershipViolationException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        // The key's space exists, as it does once the owner has a task.
        await DataLayer.TaskOfAsync(b);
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

        project.Update(project.Name, project.Description, project.KeyPrefix, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(first, token.CurrentValue);

        project.Update("Changed", null, project.KeyPrefix, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.NotEqual(first, token.CurrentValue);

        token.OriginalValue = first;
        project.Update("Again", null, project.KeyPrefix, DateTimeOffset.UtcNow);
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

        Assert.Null(task.Move(TaskMove.Reopen, null, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(first, token.CurrentValue);

        task.Move(TaskMove.Start, null, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.NotEqual(first, token.CurrentValue);

        token.OriginalValue = first;
        task.Move(TaskMove.Return, null, DateTimeOffset.UtcNow);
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
    [InlineData("\"Status\" = 5", "CK_Tasks_Status")]
    [InlineData("\"Title\" = '  '", "CK_Tasks_Title_NotBlank")]
    [InlineData("\"Status\" = 3", "CK_Tasks_CompletedUtc_Status")]
    [InlineData("\"CompletedUtc\" = now()", "CK_Tasks_CompletedUtc_Status")]
    [InlineData("\"Status\" = 2, \"StatusReason\" = 'why'", "CK_Tasks_StatusBeforeBlock")]
    [InlineData("\"Status\" = 2, \"StatusReason\" = 'why', \"StatusBeforeBlock\" = 3", "CK_Tasks_StatusBeforeBlock")]
    [InlineData("\"Status\" = 4", "CK_Tasks_StatusReason")]
    [InlineData("\"StatusReason\" = 'why'", "CK_Tasks_StatusReason")]
    [InlineData("\"Priority\" = 6", "CK_Tasks_Priority")]
    [InlineData("\"Priority\" = 0", "CK_Tasks_Priority")]
    [InlineData("\"KeyNumber\" = 0", "CK_Tasks_KeyNumber")]
    [InlineData("\"DueDate\" = DATE '1999-12-31'", "CK_Tasks_DueDate_Range")]
    [InlineData("\"DueDate\" = DATE '2101-01-01'", "CK_Tasks_DueDate_Range")]
    [InlineData("\"StartDate\" = DATE '2027-01-02', \"DueDate\" = DATE '2027-01-01'", "CK_Tasks_StartDate")]
    public async Task The_database_refuses_an_invalid_task(string assignment, string constraint)
    {
        var task = await DataLayer.TaskOfAsync(await DataLayer.NewUserAsync());

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => Sql.ExecuteAsync($"""UPDATE "Tasks" SET {assignment} WHERE "Id" = $1""", task));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Fact]
    public async Task A_status_and_priority_are_stored_as_numbers_so_that_they_sort_as_meant()
    {
        var owner = await DataLayer.NewUserAsync();
        await DataLayer.TaskOfAsync(owner);
        await using var db = DataLayer.Context(owner);
        var task = TaskItem.Create(owner, null, "TASK", 2, "Task", null, 1, new DateOnly(2027, 5, 4), DateTimeOffset.UtcNow);
        task.Move(TaskMove.Start, null, DateTimeOffset.UtcNow);
        db.Tasks.Add(task);
        await db.SaveChangesAsync(Ct);

        var row = Assert.Single(await Sql.QueryAsync("""SELECT "Priority", "DueDate"::text, "Status" FROM "Tasks" WHERE "Id" = $1""", task.Id));

        Assert.Equal([(short)1, "2027-05-04", (short)1], row);
    }

    [Fact]
    public async Task History_can_only_be_added()
    {
        var owner = await DataLayer.NewUserAsync();
        var taskId = await DataLayer.TaskOfAsync(owner);
        await using var db = DataLayer.Context(owner);
        var task = await db.Tasks.SingleAsync(t => t.Id == taskId, Ct);
        var entry = TaskHistoryEntry.Created(task, null, DateTimeOffset.UtcNow);
        db.TaskHistory.Add(entry);
        await db.SaveChangesAsync(Ct);

        db.Entry(entry).Property(h => h.NewValue).CurrentValue = "rewritten";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        db.Entry(entry).State = EntityState.Deleted;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Removing_a_user_removes_their_keys_history_and_comments_too()
    {
        var owner = await DataLayer.NewUserAsync();
        await using (var db = DataLayer.Context(owner))
        {
            var project = await DataLayer.ProjectService(db, owner).CreateAsync(new CreateProjectCommand("Mine", null), Ct);
            var projectId = Assert.IsType<ServiceResult<ProjectModel>.Ok>(project).Value.Id;
            var created = await DataLayer.TaskService(db, owner).CreateAsync(new CreateTaskCommand("t", null, projectId), Ct);
            var taskId = Assert.IsType<ServiceResult<TaskModel>.Ok>(created).Value.Id;
            db.TaskComments.Add(TaskComment.Create(owner, taskId, "note", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        await Sql.ExecuteAsync("""DELETE FROM "AspNetUsers" WHERE "Id" = $1""", owner);

        foreach (var table in new[] { "Projects", "Tasks", "TaskKeySpaces", "TaskHistory", "TaskComments" })
        {
            Assert.Equal(0L, await Sql.ScalarAsync($"""SELECT count(*) FROM "{table}" WHERE "OwnerId" = $1""", owner));
        }
    }
}
