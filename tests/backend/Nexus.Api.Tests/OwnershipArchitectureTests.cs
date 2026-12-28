using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Tests.Support;
using Nexus.Domain.Ownership;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests;

/// <summary>Guards the ownership conventions as the model grows.</summary>
public class OwnershipArchitectureTests
{
    private static readonly string SourceRoot = Path.Combine(FindRepositoryRoot(), "src", "backend");

    private static IModel DesignModel(bool withTestEntity)
    {
        var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(TestDatabase.Unreachable);
        if (withTestEntity)
        {
            TestDatabase.ConfigureModel(options);
        }

        using var context = new NexusDbContext(options.Options, new FixedCurrentUser(null));
        return context.GetService<IDesignTimeModel>().Model;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_owned_entity_has_a_query_filter_a_foreign_key_to_the_user_and_an_immutable_owner(bool withTestEntity)
    {
        var owned = DesignModel(withTestEntity).GetEntityTypes()
            .Where(t => typeof(IOwnedByUser).IsAssignableFrom(t.ClrType))
            .ToList();

        Assert.Contains(owned, t => t.ClrType.Name == "UserPreferences");
        Assert.Equal(withTestEntity, owned.Any(t => t.ClrType.Name == "TestNote"));
        foreach (var entityType in owned)
        {
            Assert.True(entityType.GetDeclaredQueryFilters().Count > 0, $"{entityType.ClrType.Name} implements IOwnedByUser and has no query filter.");

            var owner = entityType.FindProperty(nameof(IOwnedByUser.OwnerId))!;
            Assert.False(owner.IsNullable);
            Assert.Equal(PropertySaveBehavior.Throw, owner.GetAfterSaveBehavior());
            Assert.Contains(entityType.GetForeignKeys(), fk =>
                fk.Properties.Count == 1 && fk.Properties[0] == owner && fk.PrincipalEntityType.ClrType.Name == "NexusUser" && fk.DeleteBehavior == DeleteBehavior.Cascade);
        }
    }

    [Fact]
    public void The_production_model_has_no_test_only_entity()
    {
        Assert.DoesNotContain(DesignModel(withTestEntity: false).GetEntityTypes(), t => t.ClrType.Name == "TestNote");
    }

    [Fact]
    public void Preferences_are_keyed_by_their_owner()
    {
        var type = DesignModel(false).GetEntityTypes().Single(t => t.ClrType.Name == "UserPreferences");

        Assert.Equal(nameof(IOwnedByUser.OwnerId), type.FindPrimaryKey()!.Properties.Single().Name);
    }

    [Fact]
    public void The_migrations_match_the_model()
    {
        var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(TestDatabase.Unreachable);
        using var context = new NexusDbContext(options.Options, new FixedCurrentUser(null));

        Assert.False(context.Database.HasPendingModelChanges(), "The model has changes that no migration contains. Add a migration.");
    }

    [Fact]
    public void IgnoreQueryFilters_is_not_used_in_the_application()
    {
        // Adding to this list is a decision that needs a reason in the pull request. One entry finds which calendar
        // accounts the background sync should run next, and the other whose a notification from Google is. Both run
        // with no user, and return identifiers only.
        string[] allowList =
        [
            Path.Combine("Nexus.Infrastructure", "Calendars", "Google", "CalendarChannelLookup.cs"),
            Path.Combine("Nexus.Infrastructure", "Calendars", "Google", "DueCalendarAccounts.cs"),
        ];

        var offenders = ApplicationSources()
            .Where(file => File.ReadAllText(file).Contains("IgnoreQueryFilters", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(SourceRoot, file))
            .Where(file => !allowList.Contains(file))
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>Saying whom background work acts for is as sensitive as reading claims: one place does it.</summary>
    [Fact]
    public void Only_the_calendar_sync_runner_says_whom_a_scope_acts_for()
    {
        var callers = ApplicationSources()
            .Where(file => File.ReadAllText(file).Contains(".ActAs(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Equal(["CalendarSync.cs"], callers);
    }

    [Fact]
    public void Raw_sql_is_not_used_to_read_or_write_owned_data()
    {
        var offenders = ApplicationSources()
            .Where(file => file.Contains("Nexus.Infrastructure", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file =>
            {
                var text = File.ReadAllText(file);
                return text.Contains("FromSql", StringComparison.Ordinal) || text.Contains("ExecuteSql", StringComparison.Ordinal) || text.Contains("SqlQuery", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToList();

        // The one allowed use is the health check's SELECT 1, which touches no table.
        Assert.Equal(["DependencyInjection.cs"], offenders);
    }

    [Fact]
    public void No_request_type_in_the_API_has_an_identifier_owner_or_user_property()
    {
        var requests = typeof(Program).Assembly.GetTypes()
            .Where(t => t.IsClass && t.Namespace?.StartsWith("Nexus.Api", StringComparison.Ordinal) == true
                && (t.Name.EndsWith("Request", StringComparison.Ordinal) || t.Name.EndsWith("Command", StringComparison.Ordinal)))
            .ToList();

        Assert.NotEmpty(requests);

        // A request may name another record only through a property listed here. Each entry needs an application
        // check, a composite foreign key and cross-user tests.
        string[] references =
        [
            "CreateEventRequest.CalendarId", "CreateNoteFolderRequest.ParentFolderId", "CreateNoteRequest.FolderId",
            "CreateTaskRequest.ProjectId",
            "MoveNoteFolderRequest.ParentFolderId", "MoveNoteRequest.FolderId", "ProjectAssociationRequest.ProjectId",
            "UpdateTaskRequest.ProjectId",
        ];
        var offenders = requests
            .SelectMany(request => request.GetProperties().Select(property => (Type: request.Name, property.Name)))
            // A time zone identifier names an IANA zone, not a record.
            .Where(p => p.Name != "TimeZoneId")
            .Where(p => p.Name.Contains("Owner", StringComparison.OrdinalIgnoreCase)
                || p.Name.Contains("User", StringComparison.OrdinalIgnoreCase)
                || p.Name.EndsWith("Id", StringComparison.Ordinal))
            .Select(p => $"{p.Type}.{p.Name}")
            .Order(StringComparer.Ordinal)
            .ToList();

        // Exactly the allowed references: nothing else, and no stale entry in the list.
        Assert.Equal(references.Order(StringComparer.Ordinal), offenders);
    }

    [Fact]
    public void Only_the_API_reads_claims_to_find_the_current_user()
    {
        var offenders = ApplicationSources()
            .Where(file => File.ReadAllText(file).Contains("ClaimTypes.NameIdentifier", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Equal(["HttpContextCurrentUser.cs"], offenders);
    }

    private static IEnumerable<string> ApplicationSources() =>
        Directory.EnumerateFiles(SourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root from the test output folder.");
    }
}
