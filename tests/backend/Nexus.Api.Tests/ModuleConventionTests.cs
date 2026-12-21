using System.Text.RegularExpressions;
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
        Assert.Contains($"Task {task.Id} completed.", text);
        Assert.Contains($"Project {project.Id} deleted.", text);
        Assert.Contains($"Task {task.Id} deleted.", text);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
    }
}
