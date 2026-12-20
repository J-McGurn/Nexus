using System.Xml.Linq;

namespace Nexus.Api.Tests;

/// <summary>Checks that the project files keep the agreed dependency direction.</summary>
public class ArchitectureTests
{
    private static readonly string BackendRoot = Path.Combine(FindRepositoryRoot(), "src", "backend");

    [Fact]
    public void Domain_references_no_projects_or_packages()
    {
        Assert.Empty(ProjectReferences("Nexus.Domain"));
        Assert.Empty(PackageReferences("Nexus.Domain"));
    }

    [Fact]
    public void Application_references_only_Domain()
    {
        Assert.Equal(["Nexus.Domain"], ProjectReferences("Nexus.Application"));
        Assert.Empty(PackageReferences("Nexus.Application"));
    }

    [Fact]
    public void Infrastructure_references_only_Application()
    {
        Assert.Equal(["Nexus.Application"], ProjectReferences("Nexus.Infrastructure"));
    }

    [Fact]
    public void Api_references_only_Application_and_Infrastructure()
    {
        Assert.Equal(["Nexus.Application", "Nexus.Infrastructure"], ProjectReferences("Nexus.Api"));
    }

    [Theory]
    [InlineData("Nexus.Domain")]
    [InlineData("Nexus.Application")]
    public void Inner_layers_do_not_use_the_web_framework(string project)
    {
        Assert.Equal("Microsoft.NET.Sdk", Load(project).Root!.Attribute("Sdk")!.Value);
        Assert.Empty(Load(project).Descendants("FrameworkReference"));
    }

    [Fact]
    public void Persistence_packages_are_used_only_by_Infrastructure()
    {
        foreach (var project in new[] { "Nexus.Domain", "Nexus.Application", "Nexus.Api" })
        {
            Assert.DoesNotContain(
                PackageReferences(project),
                package => package.Contains("EntityFrameworkCore", StringComparison.Ordinal)
                    || package.Contains("Npgsql", StringComparison.Ordinal));
        }
    }

    private static XDocument Load(string project) =>
        XDocument.Load(Path.Combine(BackendRoot, project, $"{project}.csproj"));

    private static string[] ProjectReferences(string project) =>
        [.. Load(project).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value))
            .Order(StringComparer.Ordinal)];

    private static string[] PackageReferences(string project) =>
        [.. Load(project).Descendants("PackageReference")
            .Select(reference => reference.Attribute("Include")!.Value)];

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
