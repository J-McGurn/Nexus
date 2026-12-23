using Npgsql;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>What the calendar migrations create, what the database itself refuses, and that they reverse.</summary>
public sealed class CalendarMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Two owners, each with one calendar.
    private const string Seed =
        """
        INSERT INTO "AspNetUsers" ("Id", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
        VALUES ('00000000-0000-0000-0000-000000000001', false, false, false, false, 0),
               ('00000000-0000-0000-0000-000000000002', false, false, false, false, 0);
        INSERT INTO "Calendars" ("Id", "OwnerId", "Kind", "Name", "ColourKey", "IsVisible", "SortOrder", "CreatedUtc", "UpdatedUtc") VALUES
          ('00000000-0000-0000-0000-0000000000c1', '00000000-0000-0000-0000-000000000001', 'Personal', 'NEXUS Personal', 'blue', true, 0, now(), now()),
          ('00000000-0000-0000-0000-0000000000c2', '00000000-0000-0000-0000-000000000002', 'Personal', 'NEXUS Personal', 'blue', true, 0, now(), now());
        """;

    private static string Insert(
        string owner, string calendar, string schedule, string values) =>
        $"""
        INSERT INTO "CalendarEvents" ("Id", "OwnerId", "CalendarId", "Origin", "Title", "CreatedUtc", "UpdatedUtc", {schedule})
        VALUES (gen_random_uuid(), '00000000-0000-0000-0000-00000000000{owner}', '00000000-0000-0000-0000-0000000000c{calendar}',
                'Nexus', 'Event', now(), now(), {values})
        """;

    private const string AllDay = "\"IsAllDay\", \"StartDate\", \"EndDate\"";
    private const string Timed = "\"IsAllDay\", \"StartLocal\", \"EndLocal\", \"TimeZoneId\", \"StartUtc\", \"EndUtc\"";

    [Fact]
    public async Task The_database_refuses_an_event_in_another_owners_calendar_and_an_impossible_schedule()
    {
        await ModuleMigrationTests.WithScratchDatabaseAsync(async (migrator, scalar) =>
        {
            await migrator.MigrateAsync(cancellationToken: Ct);
            await scalar(Seed);

            await scalar(Insert("1", "1", AllDay, "true, '2026-12-23', '2026-12-24'"));
            await scalar(Insert("1", "1", Timed, "false, '2026-12-23 10:00', '2026-12-23 11:00', 'Europe/London', '2026-12-23 10:00Z', '2026-12-23 11:00Z'"));

            async Task<string> RefusedByAsync(string sql) =>
                (await Assert.ThrowsAsync<PostgresException>(() => scalar(sql))).ConstraintName!;

            Assert.Equal(
                "FK_CalendarEvents_Calendars_OwnerId_CalendarId",
                await RefusedByAsync(Insert("1", "2", AllDay, "true, '2026-12-23', '2026-12-24'")));

            // An all-day event must end after it starts, because its end is exclusive.
            Assert.Equal("CK_CalendarEvents_Schedule", await RefusedByAsync(Insert("1", "1", AllDay, "true, '2026-12-23', '2026-12-23'")));
            Assert.Equal(
                "CK_CalendarEvents_Schedule",
                await RefusedByAsync(Insert("1", "1", Timed, "false, '2026-12-23 10:00', '2026-12-23 10:00', 'Europe/London', '2026-12-23 10:00Z', '2026-12-23 10:00Z'")));
            Assert.Equal(
                "CK_CalendarEvents_Schedule",
                await RefusedByAsync(Insert("1", "1", Timed, "true, '2026-12-23 10:00', '2026-12-23 11:00', 'Europe/London', '2026-12-23 10:00Z', '2026-12-23 11:00Z'")));

            Assert.Equal(
                "IX_Calendars_OwnerId_Kind",
                await RefusedByAsync(
                    """
                    INSERT INTO "Calendars" ("Id", "OwnerId", "Kind", "Name", "ColourKey", "IsVisible", "SortOrder", "CreatedUtc", "UpdatedUtc")
                    VALUES (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', 'Personal', 'Another', 'blue', true, 3, now(), now())
                    """));

            // Removing a calendar removes its events.
            await scalar("""DELETE FROM "Calendars" WHERE "OwnerId" = '00000000-0000-0000-0000-000000000001' """);
            Assert.Equal(0L, await scalar("""SELECT count(*) FROM "CalendarEvents" """));
        });
    }

    [Fact]
    public async Task The_calendar_migrations_are_additive_and_reverse_with_data_in_place()
    {
        await ModuleMigrationTests.WithScratchDatabaseAsync(async (migrator, scalar) =>
        {
            Task<object?> CountAsync() => scalar(
                """
                SELECT (SELECT count(*) FROM information_schema.tables WHERE table_name IN ('Calendars', 'CalendarEvents'))
                     + (SELECT count(*) FROM information_schema.columns WHERE table_name = 'UserPreferences' AND column_name = 'TimeZoneId')
                     + (SELECT count(*) FROM pg_indexes WHERE indexname IN ('IX_Tasks_OwnerId_DueDate', 'IX_Projects_OwnerId_TargetDate'))
                """);

            await migrator.MigrateAsync(cancellationToken: Ct);
            await scalar(Seed);
            Assert.Equal(5L, await CountAsync());

            await migrator.MigrateAsync("AddNoteAttachments", Ct);
            Assert.Equal(0L, await CountAsync());

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(5L, await CountAsync());
        });
    }
}
