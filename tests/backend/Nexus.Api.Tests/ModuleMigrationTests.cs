using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Nexus.Api.Tests.Support;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>What the project and task migrations create, that they apply over existing data, and that they reverse.</summary>
public class ModuleMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<string>> ColumnAsync(string sql) =>
        [.. (await Sql.QueryAsync(sql)).Select(row => (string)row[0]!)];

    [Fact]
    public async Task The_migrations_were_applied_in_order()
    {
        var applied = await ColumnAsync("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" """);

        Assert.Equal(
            [
                "InitialIdentityAndPreferences", "AddProjects", "AddTasks", "AddTaskPriorityAndDueDate",
                "AddWorkflowKeysAndHistory", "AddTaskCommentsAndStartDate", "AddProjectTargetDate",
                "AddNotes", "AddNoteAttachments", "AddUserTimeZone", "AddTaskAndProjectDateIndexes", "AddCalendars",
                "AddCalendarEvents", "AddCalendarRecurrence", "AddGoogleCalendarAccounts", "AddCalendarSyncOperations", "AddCalendarPushChannels",
            ],
            applied.Select(id => id[(id.IndexOf('_') + 1)..]));
    }

    [Fact]
    public async Task No_physical_column_is_created_for_the_concurrency_token()
    {
        var columns = await ColumnAsync(
            """SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_name IN ('Projects', 'Tasks')""");

        Assert.Contains("Projects.Name", columns);
        Assert.DoesNotContain(columns, column => column.EndsWith(".xmin", StringComparison.Ordinal));
        Assert.DoesNotContain(columns, column => column.Contains("Version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_keys_indexes_and_delete_rules_are_as_agreed()
    {
        var constraints = await ColumnAsync(
            """SELECT conname || ': ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid IN ('"Projects"'::regclass, '"Tasks"'::regclass)""");
        var indexes = await ColumnAsync("""SELECT indexname FROM pg_indexes WHERE tablename IN ('Projects', 'Tasks')""");

        Assert.Contains("""AK_Projects_OwnerId_Id: UNIQUE ("OwnerId", "Id")""", constraints);
        Assert.Contains("""FK_Projects_AspNetUsers_OwnerId: FOREIGN KEY ("OwnerId") REFERENCES "AspNetUsers"("Id") ON DELETE CASCADE""", constraints);
        Assert.Contains("""FK_Tasks_AspNetUsers_OwnerId: FOREIGN KEY ("OwnerId") REFERENCES "AspNetUsers"("Id") ON DELETE CASCADE""", constraints);
        Assert.Contains(
            """FK_Tasks_Projects_OwnerId_ProjectId: FOREIGN KEY ("OwnerId", "ProjectId") REFERENCES "Projects"("OwnerId", "Id") ON DELETE RESTRICT""",
            constraints);
        foreach (var index in new[]
        {
            "IX_Projects_OwnerId_Status_Name", "IX_Tasks_OwnerId_ProjectId_Status", "IX_Tasks_OwnerId_Status_CreatedUtc",
            "IX_Tasks_OwnerId_Status_DueDate", "IX_Tasks_OwnerId_KeyPrefix_KeyNumber", "IX_Projects_OwnerId_KeyPrefix",
        })
        {
            Assert.Contains(index, indexes);
        }
    }

    /// <summary>
    /// Uses an empty database of its own, created and dropped here, because it has to move the schema backwards and
    /// forwards. It is on the same server as the test database, and its name can be nothing else.
    /// </summary>
    internal static async Task WithScratchDatabaseAsync(
        Func<IMigrator, Func<string, Task<object?>>, Task> test)
    {
        var name = $"{TestDatabase.Name}_migrations_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { Pooling = false };
        var scratch = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = name }.ConnectionString;
        await Sql.ExecuteAsync($"""CREATE DATABASE "{name}" """);
        try
        {
            var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(scratch).Options;
            await using var db = new NexusDbContext(options, new FixedCurrentUser(null));
            await using var connection = new NpgsqlConnection(scratch);
            await connection.OpenAsync(Ct);

            async Task<object?> ScalarAsync(string sql)
            {
                await using var command = new NpgsqlCommand(sql, connection);
                return await command.ExecuteScalarAsync(Ct);
            }

            await test(db.GetService<IMigrator>(), ScalarAsync);
        }
        finally
        {
            await Sql.ExecuteAsync($"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE)""");
        }
    }

    // Data as the first version of projects and tasks stored it.
    private const string Seed =
        """
        INSERT INTO "AspNetUsers" ("Id", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
        VALUES ('00000000-0000-0000-0000-000000000001', false, false, false, false, 0);
        INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "CreatedUtc", "UpdatedUtc") VALUES
          ('00000000-0000-0000-0000-0000000000a1', '00000000-0000-0000-0000-000000000001', 'Website relaunch', 'Active', '2026-01-01Z', now()),
          ('00000000-0000-0000-0000-0000000000a2', '00000000-0000-0000-0000-000000000001', 'Web shop', 'Active', '2026-01-02Z', now()),
          ('00000000-0000-0000-0000-0000000000a3', '00000000-0000-0000-0000-000000000001', '2027', 'Active', '2026-01-03Z', now());
        INSERT INTO "Tasks" ("Id", "OwnerId", "ProjectId", "Title", "Status", "Priority", "CompletedUtc", "CreatedUtc", "UpdatedUtc") VALUES
          (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000a1', 'second', 'Open', 0, NULL, '2026-02-02Z', now()),
          (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000a1', 'first', 'Completed', 3, now(), '2026-02-01Z', now()),
          (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000a2', 'shop', 'Open', 2, NULL, '2026-02-03Z', now()),
          (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', NULL, 'loose', 'Open', 1, NULL, '2026-02-04Z', now());
        """;

    private const string Tasks =
        """SELECT string_agg(concat_ws(' ', "Title", "KeyPrefix" || '-' || "KeyNumber", "Status", "Priority"), ', ' ORDER BY "Title") FROM "Tasks" """;

    [Fact]
    public async Task Existing_data_is_mapped_to_statuses_priorities_and_keys()
    {
        await WithScratchDatabaseAsync(async (migrator, scalar) =>
        {
            await migrator.MigrateAsync("AddTaskPriorityAndDueDate", Ct);
            await scalar(Seed);

            await migrator.MigrateAsync(cancellationToken: Ct);

            // Open is to do (0) and completed is done (3). High is P2, medium P3, low P4 and none P3.
            Assert.Equal("first WEB-1 3 2, loose TASK-1 0 4, second WEB-2 0 3, shop WEB2-1 0 3", await scalar(Tasks));
            Assert.Equal(
                "PRJ, WEB, WEB2",
                await scalar("""SELECT string_agg("KeyPrefix", ', ' ORDER BY "KeyPrefix") FROM "Projects" """));
            Assert.Equal(
                "PRJ:0, TASK:1, WEB:2, WEB2:1",
                await scalar("""SELECT string_agg("Prefix" || ':' || "LastNumber", ', ' ORDER BY "Prefix") FROM "TaskKeySpaces" """));
            // Nothing is made up about what happened before there was a history.
            Assert.Equal(0L, await scalar("""SELECT count(*) FROM "TaskHistory" """));
            Assert.Equal(0L, await scalar(
                "SELECT count(*) FROM information_schema.columns WHERE table_name IN ('Tasks', 'Projects') AND column_name LIKE 'Key%' AND column_default IS NOT NULL"));
        });
    }

    [Fact]
    public async Task The_note_migrations_add_tables_only_and_reverse_with_data_in_place()
    {
        await WithScratchDatabaseAsync(async (migrator, scalar) =>
        {
            Task<object?> TableCountAsync() => scalar(
                "SELECT count(*) FROM information_schema.tables WHERE table_name IN ('NoteFolders', 'Notes', 'NoteAttachments', 'NoteAttachmentContents')");
            Task<object?> ProjectColumnsAsync() => scalar(
                "SELECT string_agg(column_name || ':' || data_type, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'Projects'");

            await migrator.MigrateAsync("AddProjectTargetDate", Ct);
            await scalar(
                """
                INSERT INTO "AspNetUsers" ("Id", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ('00000000-0000-0000-0000-000000000001', false, false, false, false, 0);
                INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber") VALUES ('00000000-0000-0000-0000-000000000001', 'WEB', 0);
                INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "KeyPrefix", "CreatedUtc", "UpdatedUtc")
                VALUES ('00000000-0000-0000-0000-0000000000a1', '00000000-0000-0000-0000-000000000001', 'Web', 'Active', 'WEB', now(), now());
                """);
            var before = await ProjectColumnsAsync();

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(4L, await TableCountAsync());
            Assert.Equal(before, await ProjectColumnsAsync());
            await scalar(
                """
                INSERT INTO "NoteFolders" ("Id", "OwnerId", "Name", "Position", "ProjectMode", "ProjectId", "CreatedUtc", "UpdatedUtc")
                VALUES ('00000000-0000-0000-0000-0000000000f1', '00000000-0000-0000-0000-000000000001', 'F', 0, 'Project', '00000000-0000-0000-0000-0000000000a1', now(), now());
                INSERT INTO "Notes" ("Id", "OwnerId", "FolderId", "Title", "Content", "PlainText", "Position", "ProjectMode", "CreatedUtc", "UpdatedUtc")
                VALUES ('00000000-0000-0000-0000-0000000000b1', '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000f1', 'N', '{}', '', 0, 'Inherit', now(), now());
                INSERT INTO "NoteAttachments" ("Id", "OwnerId", "NoteId", "FileName", "Kind", "ContentType", "SizeBytes", "CreatedUtc")
                VALUES ('00000000-0000-0000-0000-0000000000c1', '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000b1', 'a.pdf', 'File', 'application/pdf', 1, now());
                INSERT INTO "NoteAttachmentContents" ("AttachmentId", "OwnerId", "Data")
                VALUES ('00000000-0000-0000-0000-0000000000c1', '00000000-0000-0000-0000-000000000001', '\\x01');
                """);

            await migrator.MigrateAsync("AddNotes", Ct);
            Assert.Equal(2L, await TableCountAsync());
            await migrator.MigrateAsync("AddProjectTargetDate", Ct);
            Assert.Equal(0L, await TableCountAsync());
            Assert.Equal(1L, await scalar("""SELECT count(*) FROM "Projects" """));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(4L, await TableCountAsync());
        });
    }

    [Fact]
    public async Task Every_migration_reverses_with_data_in_place_and_applies_again()
    {
        await WithScratchDatabaseAsync(async (migrator, scalar) =>
        {
            Task<object?> TableCountAsync() => scalar(
                "SELECT count(*) FROM information_schema.tables WHERE table_name IN ('Projects', 'Tasks', 'TaskKeySpaces', 'TaskHistory', 'TaskComments')");

            await migrator.MigrateAsync("AddTaskPriorityAndDueDate", Ct);
            await scalar(Seed);
            await migrator.MigrateAsync(cancellationToken: Ct);
            // A task in a status that the old schema does not have.
            await scalar("""UPDATE "Tasks" SET "Status" = 4, "StatusReason" = 'why' WHERE "Title" = 'shop' """);

            await migrator.MigrateAsync("AddTaskPriorityAndDueDate", Ct);
            Assert.Equal(
                "first Completed 3, loose Open 1, second Open 2, shop Open 2",
                await scalar("""SELECT string_agg(concat_ws(' ', "Title", "Status", "Priority"), ', ' ORDER BY "Title") FROM "Tasks" """));
            Assert.Equal(2L, await TableCountAsync());

            await migrator.MigrateAsync("InitialIdentityAndPreferences", Ct);
            Assert.Equal(0L, await TableCountAsync());
            Assert.Equal(1L, await scalar("""SELECT count(*) FROM "AspNetUsers" """));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(5L, await TableCountAsync());
            await migrator.MigrateAsync(Migration.InitialDatabase, Ct);
            Assert.Equal(0L, await TableCountAsync());
            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(5L, await TableCountAsync());
        });
    }
}
