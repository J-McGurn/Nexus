using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>Rules that hold for every module: its boundary, and what it may log.</summary>
public sealed class ModuleConventionTests
{
    /// <summary>A module's services may read another module's tables without tracking, and may never write them.</summary>
    [Theory]
    [InlineData("Projects", "Tasks")]
    [InlineData("Tasks", "Projects")]
    [InlineData("Notes", "Projects")]
    [InlineData("Calendars", "Tasks")]
    [InlineData("Calendars", "Projects")]
    public void A_module_only_reads_the_tables_of_another_module(string module, string otherTable)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        var folder = Path.Combine(directory!.FullName, "src", "backend", "Nexus.Infrastructure", module);
        var statements = Directory.EnumerateFiles(folder, "*.cs")
            .SelectMany(file => File.ReadAllText(file).Split(';'))
            .Where(statement => Regex.IsMatch(statement, $@"\bdb\.{otherTable}\b|\bSet<{(otherTable == "Tasks" ? "TaskItem" : "Project")}>"))
            .ToList();

        Assert.NotEmpty(statements);
        foreach (var statement in statements)
        {
            Assert.Matches($@"db\.{otherTable}\s*\.AsNoTracking\(\)", statement);
            Assert.DoesNotMatch(@"Execute(Update|Delete)|\.(Add|Update|Remove|Attach)(Range)?\(", statement);
        }
    }

    /// <summary>
    /// The generic guards (no redirect, no unsafe request without a token) walk every endpoint. This makes sure the
    /// project and task endpoints are among those walked, and that each one needs authentication.
    /// </summary>
    [Fact]
    public async Task Every_project_and_task_endpoint_is_enumerated_by_the_guards_and_requires_authorization()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        using var client = factory.CreateTestClient();
        _ = await client.GetAsync("/api/v1/me");

        var endpoints = TestEndpointRegistry.AllEndpoints(factory.Services)
            .Where(e => Regex.IsMatch(e.RoutePattern.RawText!, "^/api/v1/(projects|tasks)"))
            .ToList();
        var routes = endpoints
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]} {e.RoutePattern.RawText!.TrimEnd('/')}")
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "DELETE /api/v1/projects/{id:guid}", "DELETE /api/v1/tasks/{id:guid}",
                "DELETE /api/v1/tasks/{id:guid}/comments/{commentId:guid}",
                "GET /api/v1/projects", "GET /api/v1/projects/key-suggestion", "GET /api/v1/projects/{id:guid}",
                "GET /api/v1/projects/{id:guid}/activity", "GET /api/v1/tasks", "GET /api/v1/tasks/{id:guid}",
                "GET /api/v1/tasks/{id:guid}/comments", "GET /api/v1/tasks/{id:guid}/feed", "GET /api/v1/tasks/{id:guid}/history",
                "POST /api/v1/projects", "POST /api/v1/projects/{id:guid}/archive", "POST /api/v1/projects/{id:guid}/target-date",
                "POST /api/v1/projects/{id:guid}/unarchive",
                "POST /api/v1/tasks", "POST /api/v1/tasks/{id:guid}/comments", "POST /api/v1/tasks/{id:guid}/due-date",
                "POST /api/v1/tasks/{id:guid}/moves",
                "PUT /api/v1/projects/{id:guid}", "PUT /api/v1/tasks/{id:guid}",
                "PUT /api/v1/tasks/{id:guid}/comments/{commentId:guid}",
            ],
            routes);
        Assert.All(endpoints, e => Assert.NotEmpty(e.Metadata.GetOrderedMetadata<IAuthorizeData>()));
    }

    [Fact]
    public async Task Every_calendar_endpoint_is_enumerated_by_the_guards_and_requires_authorization()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        using var client = factory.CreateTestClient();
        _ = await client.GetAsync("/api/v1/me");

        var endpoints = TestEndpointRegistry.AllEndpoints(factory.Services)
            .Where(e => Regex.IsMatch(e.RoutePattern.RawText!, "^/api/v1/calendars?(/|$)"))
            .ToList();
        var routes = endpoints
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]} {e.RoutePattern.RawText!.TrimEnd('/')}")
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "DELETE /api/v1/calendar/events/{id:guid}", "GET /api/v1/calendar/events/{id:guid}",
                "GET /api/v1/calendar/google", "GET /api/v1/calendar/google/calendars",
                "GET /api/v1/calendar/google/callback", "GET /api/v1/calendar/items",
                "GET /api/v1/calendar/notices", "GET /api/v1/calendars", "POST /api/v1/calendar/events", "POST /api/v1/calendar/events/{id:guid}/discard",
                "POST /api/v1/calendar/events/{id:guid}/reschedule",
                "POST /api/v1/calendar/events/{id:guid}/retry", "POST /api/v1/calendar/google/authorisations",
                "POST /api/v1/calendar/google/authorisations/complete",
                "POST /api/v1/calendar/google/disconnect", "POST /api/v1/calendar/google/sync",
                "POST /api/v1/calendar/notices/{id:guid}/dismiss", "PUT /api/v1/calendar/events/{id:guid}",
                "PUT /api/v1/calendar/google/calendars/{calendarId:guid}",
                "PUT /api/v1/calendars/{id:guid}",
            ],
            routes);
        Assert.All(endpoints, e => Assert.NotEmpty(e.Metadata.GetOrderedMetadata<IAuthorizeData>()));
        // Only Google's redirect target is open to an anonymous request, and it reads and writes nothing.
        Assert.Equal(
            ["/api/v1/calendar/google/callback"],
            endpoints.Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null).Select(e => e.RoutePattern.RawText).Distinct());
    }

    [Fact]
    public void The_projects_and_tasks_modules_do_not_read_or_write_the_notes_tables()
    {
        var infrastructure = Path.Combine(RepositoryRoot(), "src", "backend", "Nexus.Infrastructure");
        var sources = Directory.EnumerateFiles(Path.Combine(infrastructure, "Projects"), "*.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(infrastructure, "Tasks"), "*.cs"));

        // They ask the Notes module's service instead.
        Assert.All(sources, file => Assert.DoesNotMatch(@"\bdb\.Note|\bSet<Note", File.ReadAllText(file)));
    }

    /// <summary>As the test below, for the note and folder endpoints.</summary>
    [Fact]
    public async Task Every_note_endpoint_is_enumerated_by_the_guards_and_requires_authorization()
    {
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString);
        using var client = factory.CreateTestClient();
        _ = await client.GetAsync("/api/v1/me");

        var endpoints = TestEndpointRegistry.AllEndpoints(factory.Services)
            .Where(e => Regex.IsMatch(e.RoutePattern.RawText!, "^/api/v1/(notes|note-folders)"))
            .ToList();
        var routes = endpoints
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]} {e.RoutePattern.RawText!.TrimEnd('/')}")
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "DELETE /api/v1/note-folders/{id:guid}", "DELETE /api/v1/notes/{id:guid}",
                "DELETE /api/v1/notes/{id:guid}/attachments/{attachmentId:guid}",
                "GET /api/v1/note-folders/{id:guid}/deletion-summary", "GET /api/v1/notes/search", "GET /api/v1/notes/tree",
                "GET /api/v1/notes/{id:guid}", "GET /api/v1/notes/{id:guid}/attachments/{attachmentId:guid}",
                "POST /api/v1/note-folders", "POST /api/v1/note-folders/{id:guid}/move", "POST /api/v1/notes",
                "POST /api/v1/notes/{id:guid}/attachments", "POST /api/v1/notes/{id:guid}/move",
                "PUT /api/v1/note-folders/{id:guid}", "PUT /api/v1/notes/{id:guid}",
            ],
            routes);
        Assert.All(endpoints, e => Assert.NotEmpty(e.Metadata.GetOrderedMetadata<IAuthorizeData>()));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "backend", "Nexus.slnx")))
        {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }

    [Fact]
    public async Task Names_titles_descriptions_and_search_text_are_never_logged()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new NexusApiFactory(TestDatabase.ConnectionString)
        {
            ConfigureServices = services => services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)),
        };
        var (client, _) = await factory.NewUserAsync();

        var project = await client.CreateProjectAsync("zebra-name", "zebra-project-description");
        var task = await client.CreateTaskAsync("zebra-title", project.Id, description: "zebra-task-description");
        await client.ListProjectsAsync("?q=zebra-search");
        await client.ListTasksAsync("?q=zebra-search");
        await client.PutAsync($"{ProjectsPath}/{project.Id}", new { name = "zebra-renamed", version = project.Version });
        await client.CompleteTaskAsync(task.Id);
        await client.PostAsync($"{ProjectsPath}/{project.Id}/archive");
        await client.DeleteAsync($"{ProjectsPath}/{project.Id}");
        await client.DeleteAsync($"{TasksPath}/{task.Id}");

        var text = string.Join('\n', logs.Entries.Select(e =>
            $"{e.Message}\n{e.Exception}\n{string.Join(' ', e.ScopeValues.Select(v => $"{v.Key}={v.Value}"))}"));

        Assert.Contains($"Project {project.Id} created.", text);
        Assert.Contains($"Task {task.Id} moved.", text);
        Assert.Contains($"Project {project.Id} deleted.", text);
        Assert.Contains($"Task {task.Id} deleted.", text);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
    }
}
