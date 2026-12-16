using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class OpenProjectTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Open project ");
    private readonly ProjectStorage _storage = new();
    private readonly ResourceLimits _limits = new(new AppSettings());
    private string PathToFile => Path.Combine(_temp.FullName, "Test.vmsproj");
    private static AdventureProject Trip() => new("Summer", AdventureActivity.Canoeing, "Lake", "North",
        new DateOnly(2026, 7, 1), new ProjectGrid(18, Hemisphere.North))
    {
        RouteSegments = [[new(-75, 46), new(-75.01, 46.01)], [new(-75.02, 46.02)]]
    };

    public void Dispose() => _temp.Delete(true);

    [Fact]
    public async Task MovedProjectRestoresCurrentModelsAndRetainsItsSaveDestination()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_temp.FullName, "before")).FullName;
        var trip = Trip();
        var source = CommercialUseTests.Sample();
        trip.Sources.Register(source);
        trip.Theme.SetOverrides(trip.Theme.Overrides with { StarSizePixels = 15.5f });
        using (var files = new ProjectAssets(folder))
        {
            var store = new ManagedAssetStore(trip, files, _limits);
            await store.CopyApprovedMapAsync(new MemoryStream("fixture"u8.ToArray()), source.Id, CommercialUseTests.Digest);
        }
        ExportLayer[] layers = [new(new("Water", source.Id, true), CommercialUseTests.Digest)];
        trip.CommercialUse.ReviewVisible(trip.Sources, layers, _ => ReviewDecision.ConfirmCommercialVideoRights);
        await _storage.SaveAsync(trip, Path.Combine(folder, "Trip.vmsproj"), _limits);
        string moved = Path.Combine(_temp.FullName, "after");
        Directory.Move(folder, moved);
        string path = Path.Combine(moved, "Trip.vmsproj");

        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        var loaded = shell.Project!;
        Assert.Equal(path, shell.ProjectPath);
        Assert.False(shell.HasUnsavedProject);
        Assert.Equal("Canoeing", shell.ActivityName);
        Assert.Equal(trip.ProjectId, loaded.ProjectId);
        Assert.Equal(trip.Name, loaded.Name);
        Assert.Equal(trip.Title, loaded.Title);
        Assert.Equal(trip.Region, loaded.Region);
        Assert.Equal(trip.Date, loaded.Date);
        Assert.Equal(trip.Grid, loaded.Grid);
        Assert.Equal(trip.Theme.Current, loaded.Theme.Current);
        Assert.Equal(2, loaded.RouteSegments.Length);
        Assert.Equal(trip.RouteSegments[0].ToArray(), loaded.RouteSegments[0].ToArray());
        Assert.Equal(trip.RouteSegments[1].Single(), loaded.RouteSegments[1].Single());
        Assert.Equal(source, loaded.Sources.Find(source.Id));
        Assert.Equal(trip.Assets.Single(), loaded.Assets.Single());
        Assert.NotNull(loaded.CommercialUse.ReviewVisible(loaded.Sources, layers,
            _ => throw new Exception("Unchanged approvals must survive reopening.")));
        Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
        var second = await _storage.OpenAsync(path, _limits);
        Assert.Equal(loaded.ProjectId, second.Project.ProjectId);
        Assert.Equal(loaded.RouteSegments[1].Single(), second.Project.RouteSegments[1].Single());
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("missing-coordinate")]
    [InlineData("bad-coordinate")]
    [InlineData("bad-grid")]
    [InlineData("wrong-zone")]
    [InlineData("missing-theme")]
    [InlineData("future")]
    [InlineData("bad-asset")]
    [InlineData("missing-file")]
    public async Task InvalidCandidateNeverReplacesActiveProjectOrRequestsDiscard(string fault)
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new NewProjectViewModel { Name = "First", Title = "Hike", Region = "West" }, () => false));
        var previous = shell.Project;
        var status = shell.SaveStatus;
        await _storage.SaveAsync(Trip(), PathToFile, _limits);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(PathToFile))!;
        switch (fault)
        {
            case "missing-coordinate": json["RouteSegments"]![0]![0]!.AsObject().Remove("Longitude"); break;
            case "bad-coordinate": json["RouteSegments"]![0]![0]!["Latitude"] = 91; break;
            case "wrong-zone": json["Grid"]!["Zone"] = 12; break;
            case "bad-grid": json["Grid"]!["Zone"] = 70; break;
            case "missing-theme": json.AsObject().Remove("Theme"); break;
            case "future": json["Version"] = 999; break;
            case "bad-asset":
                json["Assets"] = JsonSerializer.SerializeToNode(new[]
                {
                    new ProjectAsset(Guid.NewGuid(), AssetKind.Map, Guid.NewGuid(), "Assets/../outside", 4, CommercialUseTests.Digest)
                });
                break;
        }
        await File.WriteAllTextAsync(PathToFile, fault == "broken" ? "{" : json.ToJsonString());
        var path = fault == "missing-file" ? PathToFile + ".missing.vmsproj" : PathToFile;
        Assert.False(await shell.OpenProjectAsync(path, () => throw new Exception("Invalid project.")));
        Assert.False(string.IsNullOrWhiteSpace(shell.OpenError));
        if (fault == "future") Assert.Contains("newer version", shell.OpenError);
        Assert.Same(previous, shell.Project);
        Assert.Equal(status, shell.SaveStatus);
        Assert.Null(shell.ProjectPath);
        Assert.True(shell.HasUnsavedProject);
        Assert.False(shell.IsBusy);
    }

    [Fact]
    public async Task CancelAndDeclinedReplacementRetainSessionAndSaveReceipt()
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "First", Title = "Hike", Region = "West" }, () => false));
        var current = shell.Project;
        await _storage.SaveAsync(Trip(), PathToFile, _limits);
        Assert.False(await shell.OpenProjectAsync(PathToFile, () => false));
        Assert.Null(shell.OpenError);
        Assert.Same(current, shell.Project);

        string original = Path.Combine(_temp.FullName, "First.vmsproj");
        Assert.True(await shell.SaveProjectAsync(original));
        Assert.False(await shell.OpenProjectAsync(PathToFile, () => true, new CancellationToken(true)));
        Assert.Null(shell.OpenError);
        Assert.False(await shell.OpenProjectAsync("wrong.txt", () => true));
        Assert.Equal(original, shell.ProjectPath);
        Assert.Same(current, shell.Project);
        Assert.True(await shell.SaveProjectAsync(original));
        Assert.True(await shell.OpenProjectAsync(PathToFile, () => false));
        Assert.Null(shell.OpenError);
        Assert.NotSame(current, shell.Project);
    }

    [Fact]
    public async Task EnforcesConfiguredByteAndPointBudgets()
    {
        await _storage.SaveAsync(Trip(), PathToFile, _limits);
        var small = new ResourceLimits(new AppSettings(ProjectMiB: 1, SampleCount: 2));
        await Assert.ThrowsAsync<InvalidDataException>(() => _storage.OpenAsync(PathToFile, small));
        var json = JsonNode.Parse(await File.ReadAllTextAsync(PathToFile))!;
        json["RouteSegments"]![0]![0] = "malformed point";
        await File.WriteAllTextAsync(PathToFile, json.ToJsonString());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => _storage.OpenAsync(PathToFile, small));
        Assert.Contains("GPS samples", error.Message);
        await File.WriteAllBytesAsync(PathToFile, new byte[ResourceLimits.BytesPerMiB + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => _storage.OpenAsync(PathToFile, small));
    }
}
