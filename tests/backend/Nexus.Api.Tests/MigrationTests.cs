using Npgsql;
using Nexus.Api.Tests.Support;

namespace Nexus.Api.Tests;

/// <summary>
/// Checks what the first migration really created in the test database: the schema carries
/// what later external login, recovery and verification need, and the database itself keeps addresses unique.
/// </summary>
public class MigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    [Fact]
    public async Task The_migrations_were_applied_and_recorded()
    {
        var applied = await QueryAsync("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" """);

        Assert.Contains(applied, id => id.EndsWith("_InitialIdentityAndPreferences", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("AspNetUsers")]
    [InlineData("AspNetUserLogins")]
    [InlineData("AspNetUserTokens")]
    [InlineData("AspNetUserClaims")]
    [InlineData("AspNetRoles")]
    [InlineData("AspNetUserRoles")]
    [InlineData("AspNetRoleClaims")]
    [InlineData("UserPreferences")]
    public async Task The_full_identity_store_schema_and_the_preferences_table_exist(string table)
    {
        var tables = await QueryAsync("""SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'""");

        Assert.Contains(table, tables);
    }

    [Fact]
    public async Task The_user_table_has_the_email_confirmed_column_and_uses_guid_keys()
    {
        var columns = await QueryAsync("""SELECT column_name || ':' || data_type FROM information_schema.columns WHERE table_name = 'AspNetUsers'""");

        Assert.Contains("EmailConfirmed:boolean", columns);
        Assert.Contains("Id:uuid", columns);
        Assert.Contains("SecurityStamp:text", columns);
    }

    [Fact]
    public async Task A_unique_index_on_the_normalised_user_name_makes_the_address_unique_in_the_database()
    {
        var indexes = await QueryAsync(
            """SELECT indexdef FROM pg_indexes WHERE tablename = 'AspNetUsers' AND indexname = 'UserNameIndex'""");

        var definition = Assert.Single(indexes);
        Assert.Contains("UNIQUE", definition, StringComparison.Ordinal);
        Assert.Contains("NormalizedUserName", definition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_preferences_table_is_keyed_by_the_owner_with_a_cascading_foreign_key_to_the_user()
    {
        var keys = await QueryAsync(
            """
            SELECT kcu.column_name FROM information_schema.table_constraints tc
            JOIN information_schema.key_column_usage kcu ON tc.constraint_name = kcu.constraint_name
            WHERE tc.table_name = 'UserPreferences' AND tc.constraint_type = 'PRIMARY KEY'
            """);
        var cascade = await QueryAsync(
            """
            SELECT delete_rule FROM information_schema.referential_constraints rc
            JOIN information_schema.table_constraints tc ON rc.constraint_name = tc.constraint_name
            WHERE tc.table_name = 'UserPreferences'
            """);

        Assert.Equal(["OwnerId"], keys);
        Assert.Equal(["CASCADE"], cascade);
    }

    [Fact]
    public void The_migrations_contain_nothing_for_the_test_only_entity()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        var migrations = Path.Combine(directory!.FullName, "src", "backend", "Nexus.Infrastructure", "Persistence", "Migrations");
        var text = string.Concat(Directory.EnumerateFiles(migrations, "*.cs").Select(File.ReadAllText));

        Assert.DoesNotContain("TestNote", text, StringComparison.Ordinal);
    }
}
