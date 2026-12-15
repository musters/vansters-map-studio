using System;
using System.IO;
using System.Linq;
using System.Text.Json;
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
    public void ApplicationHasNoNuGetDependencies()
    {
        var path = Path.Combine(RepositoryRoot(), "src", "VanstersMapStudio", "packages.lock.json");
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
