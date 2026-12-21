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
    public async Task The_three_migrations_were_applied_in_order()
    {
        var applied = await ColumnAsync("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" """);

        Assert.Equal(
            ["InitialIdentityAndPreferences", "AddProjects", "AddTasks", "AddTaskPriorityAndDueDate"],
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
            "IX_Tasks_OwnerId_Status_DueDate",
        })
        {
            Assert.Contains(index, indexes);
        }
    }

    /// <summary>
    /// Uses an empty database of its own, created and dropped here, because it has to move the schema backwards and
    /// forwards. It is on the same server as the test database, and its name can be nothing else.
    /// </summary>
    [Fact]
    public async Task Existing_data_survives_the_later_migrations_and_every_migration_reverses()
    {
        var name = $"{TestDatabase.Name}_migrations_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { Pooling = false };
        var scratch = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = name }.ConnectionString;
        await Sql.ExecuteAsync($"""CREATE DATABASE "{name}" """);
        try
        {
            var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(scratch).Options;
            await using var db = new NexusDbContext(options, new FixedCurrentUser(null));
            var migrator = db.GetService<IMigrator>();
            await using var connection = new NpgsqlConnection(scratch);
            await connection.OpenAsync(Ct);

            async Task<object?> ScalarAsync(string sql)
            {
                await using var command = new NpgsqlCommand(sql, connection);
                return await command.ExecuteScalarAsync(Ct);
            }

            Task<object?> TableCountAsync() => ScalarAsync(
                "SELECT count(*) FROM information_schema.tables WHERE table_name IN ('Projects', 'Tasks')");

            await migrator.MigrateAsync("AddTasks", Ct);
            await ScalarAsync(
                """
                INSERT INTO "AspNetUsers" ("Id", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ('00000000-0000-0000-0000-000000000001', false, false, false, false, 0);
                INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "CreatedUtc", "UpdatedUtc")
                VALUES ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001', 'Existing', 'Active', now(), now());
                INSERT INTO "Tasks" ("Id", "OwnerId", "ProjectId", "Title", "Status", "CreatedUtc", "UpdatedUtc")
                VALUES ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', 'Existing', 'Open', now(), now());
                """);

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal("0|none", await ScalarAsync("""SELECT "Priority"::text || '|' || coalesce("DueDate"::text, 'none') FROM "Tasks" """));

            await migrator.MigrateAsync("AddTasks", Ct);
            Assert.Equal(0L, await ScalarAsync(
                "SELECT count(*) FROM information_schema.columns WHERE table_name = 'Tasks' AND column_name IN ('Priority', 'DueDate')"));
            Assert.Equal(1L, await ScalarAsync("""SELECT count(*) FROM "Tasks" """));

            await migrator.MigrateAsync("AddProjects", Ct);
            Assert.Equal(1L, await TableCountAsync());
            Assert.Equal(1L, await ScalarAsync("""SELECT count(*) FROM "Projects" """));

            await migrator.MigrateAsync("InitialIdentityAndPreferences", Ct);
            Assert.Equal(0L, await TableCountAsync());
            Assert.Equal(1L, await ScalarAsync("""SELECT count(*) FROM "AspNetUsers" """));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(2L, await TableCountAsync());

            await migrator.MigrateAsync(Migration.InitialDatabase, Ct);
            Assert.Equal(0L, await TableCountAsync());
            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(2L, await TableCountAsync());
        }
        finally
        {
            await Sql.ExecuteAsync($"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE)""");
        }
    }
}
