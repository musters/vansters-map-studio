using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace VanstersMapStudio.Tests;

public class DependencyTests
{
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "VanstersMapStudio.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new DirectoryNotFoundException("Solution root not found.");
    }

    [Fact]
    public void DomainLoadsWithoutDesktopDependencies()
    {
        var core = Assembly.Load("VanstersMapStudio.Core");
        Assert.DoesNotContain(core.GetReferencedAssemblies(), reference =>
            reference.Name is "PresentationCore" or "PresentationFramework" or "WindowsBase");
        Assert.Null(core.GetCustomAttribute<TargetPlatformAttribute>());
    }

    [Theory]
    [InlineData("VanstersMapStudio.Core")]
    [InlineData("VanstersMapStudio.Infrastructure", "VanstersMapStudio.Core")]
    [InlineData("VanstersMapStudio.Rendering", "VanstersMapStudio.Core")]
    [InlineData("VanstersMapStudio.Export", "VanstersMapStudio.Core")]
    [InlineData("VanstersMapStudio", "VanstersMapStudio.Core", "VanstersMapStudio.Export",
        "VanstersMapStudio.Infrastructure", "VanstersMapStudio.Rendering")]
    public void ProductionProjectsRespectLayerBoundaries(string name, params string[] expected)
    {
        var directory = Path.Combine(RepositoryRoot(), "src", name);
        var project = XDocument.Load(Path.Combine(directory, name + ".csproj"));
        var references = project.Descendants("ProjectReference")
            .Select(item => Path.GetFileNameWithoutExtension(item.Attribute("Include")!.Value))
            .Order(StringComparer.Ordinal);
        Assert.Equal(expected, references);

        if (name != "VanstersMapStudio")
            Assert.Empty(project.Descendants("UseWPF"));

        var path = Path.Combine(directory, "packages.lock.json");
        using var graph = JsonDocument.Parse(File.ReadAllText(path));
        var targets = graph.RootElement.GetProperty("dependencies").EnumerateObject();
        Assert.NotEmpty(targets);
        foreach (var target in targets)
            Assert.All(target.Value.EnumerateObject(), entry =>
                Assert.Equal("Project", entry.Value.GetProperty("type").GetString()));
    }

    [Fact]
    public void InventoryMatchesLockedTestPackages()
    {
        var root = RepositoryRoot();
        var path = Path.Combine(root, "tests", "VanstersMapStudio.Tests", "packages.lock.json");
        using var graph = JsonDocument.Parse(File.ReadAllText(path));
        var packages = graph.RootElement.GetProperty("dependencies").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .Where(entry => entry.Value.GetProperty("type").GetString() != "Project")
            .ToArray();

        var rows = File.ReadLines(Path.Combine(root, "DEPENDENCIES.md"))
            .Where(line => line.StartsWith("| ", StringComparison.Ordinal))
            .Skip(2) // Table heading and separator
            .Select(line => line.Trim('|').Split('|', StringSplitOptions.TrimEntries))
            .ToDictionary(row => row[0]);

        Assert.NotEmpty(packages);
        Assert.Equal(packages.Length, rows.Count);
        foreach (var package in packages)
        {
            var row = rows[package.Name];
            Assert.Equal(package.Value.GetProperty("resolved").GetString(), row[1]);
            Assert.Contains(row[2], new[] { "MIT", "Apache-2.0" });
            Assert.Equal(package.Value.GetProperty("type").GetString(), row[3]);
        }
    }
}
