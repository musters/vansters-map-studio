using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class AttributionManifestTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Credits ");
    private readonly AdventureProject _project = new("Private trip", AdventureActivity.Hiking, "Home", "North")
    {
        RouteSegments = [[new(-75.123456, 45), new(-75.123457, 45)]]
    };
    private string Output => Path.Combine(_folder.FullName, "Lake.mp4");
    public void Dispose() => _folder.Delete(true);

    private static ExportLayer Layer(MapSource source, bool visible = true) =>
        new(new("Private layer", source.Id, visible), CommercialUseTests.Digest);

    [Fact]
    public async Task SidecarsFollowFinalSelectionAndPreserveExactNoticesInOrder()
    {
        var atlas = CommercialUseTests.Sample() with
        {
            Provider = "Atlas Québec", PublicUrl = "https://example.org/maps?v=1&lang=fr",
            Attribution = "© Cartes \"Île\"\nSecond notice", Licence = "Example licence 1.2"
        };
        var local = CommercialUseTests.Sample() with
        {
            Origin = SourceOrigin.OriginalArtwork, Provider = "Artist", Attribution = "None"
        };
        var hidden = CommercialUseTests.Sample() with { Provider = "Hidden provider" };
        var excluded = CommercialUseTests.Sample() with { Provider = "Excluded provider" };
        foreach (var source in new[] { local, hidden, excluded, atlas }) _project.Sources.Register(source);
        var selection = new AssetCheck([], [Layer(hidden, false), Layer(atlas), Layer(excluded), Layer(local), Layer(atlas)]);
        var job = AttributionManifest.Review(_project, selection, review => review.Source == excluded
            ? ReviewDecision.HideLayer : ReviewDecision.ConfirmCommercialVideoRights)!;
        Assert.Equal([atlas.Id, local.Id, atlas.Id], job.Layers.Select(item => item.Layer.SourceId));
        _project.Sources.Register(CommercialUseTests.Sample() with { Provider = "Later edit" });
        await File.WriteAllTextAsync(Output, "prior media");
        var files = await job.StageAsync(Output);
        Assert.Equal(Output + ".credits.txt", files.Text);
        Assert.Equal(Output + ".credits.json", files.Json);
        Assert.Equal("prior media", await File.ReadAllTextAsync(Output));
        var text = await File.ReadAllTextAsync(files.Text);
        var json = await File.ReadAllTextAsync(files.Json);
        using var document = JsonDocument.Parse(json);
        var sources = document.RootElement.GetProperty("Sources");
        Assert.Equal(2, sources.GetArrayLength());
        Assert.Equal(2, text.Split("Provider: ").Length - 1);
        Assert.True(text.IndexOf(atlas.Provider, StringComparison.Ordinal) < text.IndexOf(local.Provider, StringComparison.Ordinal));
        Assert.Equal(atlas.Id, sources[0].GetProperty("SourceId").GetGuid());
        Assert.Equal(local.Id, sources[1].GetProperty("SourceId").GetGuid());
        Assert.Equal(JsonValueKind.Null, sources[1].GetProperty("PublicUrl").ValueKind);
        foreach (var field in new[] { "Provider", "DatasetVersion", "Licence", "PermittedUse", "Attribution", "PublicUrl", "AcquiredOn" })
            Assert.Contains(sources[0].GetProperty(field).GetString()!, text);
        Assert.Equal(atlas.Attribution, sources[0].GetProperty("Attribution").GetString());
        Assert.Equal(atlas.PublicUrl, sources[0].GetProperty("PublicUrl").GetString());
        Assert.Equal("2026-02-11", sources[0].GetProperty("AcquiredOn").GetString());
        foreach (var value in new[] { hidden.Provider, excluded.Provider, "Later edit", _project.Name,
            "Private layer", "75.123456", _folder.Name, CommercialUseTests.Digest })
            Assert.DoesNotContain(value, text + json);
        var again = await job.StageAsync(Output + ".repeat");
        Assert.Equal(text, await File.ReadAllTextAsync(again.Text));
        Assert.Equal(json, await File.ReadAllTextAsync(again.Json));
    }

    [Fact]
    public void CancelledMissingOrStaleReviewsCannotYieldCredits()
    {
        var source = CommercialUseTests.Sample();
        var layer = Layer(source);
        Assert.Null(AttributionManifest.Review(_project, new([], [layer]), _ => ReviewDecision.ConfirmCommercialVideoRights));
        _project.Sources.Register(source);
        Assert.Null(AttributionManifest.Review(_project, new([], [layer]), _ => ReviewDecision.Cancel));
        Assert.NotNull(AttributionManifest.Review(_project, new([], [layer]), _ => ReviewDecision.ConfirmCommercialVideoRights));
        var changed = layer with { ContentSha256 = new string('A', 64) };
        Assert.Null(AttributionManifest.Review(_project, new([], [changed]), _ => ReviewDecision.Cancel));
        Assert.Empty(_folder.GetFiles());
    }

    [Theory]
    [InlineData(".credits.txt")]
    [InlineData(".credits.json")]
    public async Task CollisionPreservesExistingFileAndRemovesOnlyNewStaging(string suffix)
    {
        var job = AttributionManifest.Review(_project, new([], []), _ => throw new Exception())!;
        await File.WriteAllTextAsync(Output + suffix, "original");
        await Assert.ThrowsAsync<IOException>(() => job.StageAsync(Output));
        Assert.Single(_folder.GetFiles());
        Assert.Equal("original", await File.ReadAllTextAsync(Output + suffix));
    }

    [Fact]
    public async Task InvalidUnicodeCannotSilentlyChangeANoticeOrLeavePartialCredits()
    {
        var source = CommercialUseTests.Sample() with { Attribution = "Incomplete \uD800" };
        _project.Sources.Register(source);
        var job = AttributionManifest.Review(_project, new([], [Layer(source)]),
            _ => ReviewDecision.ConfirmCommercialVideoRights)!;
        await Assert.ThrowsAsync<EncoderFallbackException>(() => job.StageAsync(Output));
        Assert.Empty(_folder.GetFiles());
    }

    [Fact]
    public async Task SequenceCreditsStayBesideTheDirectoryAndLocalAssetsNeedVerifiedHashes()
    {
        var source = CommercialUseTests.Sample() with { Origin = SourceOrigin.UserRecording };
        _project.Sources.Register(source);
        var layer = Layer(source);
        Assert.Throws<InvalidDataException>(() => AttributionManifest.Review(_project,
            new([], [layer with { ContentSha256 = null }]), _ => throw new Exception()));
        var job = AttributionManifest.Review(_project, new([], [layer]), _ => throw new Exception())!;
        var sequence = _folder.CreateSubdirectory("Frames");
        var files = await job.StageAsync(sequence.FullName + Path.DirectorySeparatorChar);
        Assert.Empty(sequence.GetFiles());
        Assert.Equal(sequence.FullName + ".credits.txt", files.Text);
        Assert.Equal(sequence.FullName + ".credits.json", files.Json);
    }

    [Fact]
    public async Task EmptySelectionIsExplicitAndCancellationCreatesNothing()
    {
        var job = AttributionManifest.Review(_project, new([], []), _ => throw new Exception())!;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.StageAsync(Output, new CancellationToken(true)));
        Assert.Empty(_folder.GetFiles());
        var files = await job.StageAsync(Output);
        Assert.Contains("No source layers used", await File.ReadAllTextAsync(files.Text));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(files.Json));
        Assert.Equal(0, document.RootElement.GetProperty("Sources").GetArrayLength());
    }
}
