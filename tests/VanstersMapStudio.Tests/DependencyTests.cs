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
    public void ReleaseChecklistIndexesEveryOtherP0OnceWithLocalEvidence()
    {
        var root = RepositoryRoot();
        var backlog = File.ReadAllLines(Path.Combine(root, "BACKLOG.md"));
        var expected = new System.Collections.Generic.List<string>();
        string? current = null;
        foreach (string line in backlog)
        {
            if (line.StartsWith("### REQ-", StringComparison.Ordinal))
                current = line.Split(' ')[1];
            if (line.StartsWith("**Priority:** P0", StringComparison.Ordinal) && current != "REQ-117")
            {
                Assert.NotNull(current);
                expected.Add(current);
            }
        }

        var actual = new System.Collections.Generic.List<string>();
        string docs = Path.Combine(root, "docs");
        foreach (string row in File.ReadLines(Path.Combine(docs, "release-checklist.md")))
        {
            if (!row.StartsWith("| REQ-", StringComparison.Ordinal)) continue;
            var cells = row.Trim('|').Split('|', StringSplitOptions.TrimEntries);
            Assert.Equal(3, cells.Length);
            actual.AddRange(cells[0].Split(',', StringSplitOptions.TrimEntries));
            Assert.NotEmpty(cells[1]);
            var links = System.Text.RegularExpressions.Regex.Matches(cells[2], @"\]\(([^)]+)\)");
            Assert.NotEmpty(links);
            foreach (System.Text.RegularExpressions.Match link in links)
            {
                string file = link.Groups[1].Value;
                Assert.StartsWith("../tests/VanstersMapStudio.Tests/", file);
                Assert.EndsWith("Tests.cs", file);
                Assert.True(File.Exists(Path.Combine(docs, file)), $"Missing evidence for {cells[0]} in {file}");
            }
        }
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Distinct().Order(), actual.Order());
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
