using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ExportSnapshotTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Export isolation ");
    private readonly AdventureProject _trip = new("Trip", AdventureActivity.Hiking, "Original", "North");
    private readonly ResourceLimits _limits = new(new());
    private string At(string path) => Path.Combine(_folder.FullName, path);
    private string Managed(Guid? id) => At(_trip.Assets[id!.Value].RelativePath);
    public void Dispose() => _folder.Delete(true);

    private async Task PrepareAsync()
    {
        const string gpx = "<gpx version='1.1' xmlns='http://www.topografix.com/GPX/1/1'>" +
            "<trk><trkseg><trkpt lon='-75.006' lat='46'/><trkpt lon='-74.994' lat='46'/></trkseg></trk></gpx>";
        await File.WriteAllTextAsync(At("input.gpx"), gpx);
        _trip.ImportRecording(await new RecordingImporter().ImportAsync(At("input.gpx"), _folder.FullName,
            null, _limits, default));
        await new ReferenceRouteStore(_trip, _folder.FullName, _limits).ImportAsync(At("input.gpx"),
            CommercialUseTests.Sample() with { Attribution = "Trail credit" }, default);
        _trip.ShowReference(_trip.ReferenceTerms!);
    }

    private Task<bool> Run(Func<ExportSnapshot, CancellationToken, Task> consume,
        ReviewDecision decision = ReviewDecision.ConfirmCommercialVideoRights, Guid? minimap = null,
        CancellationToken token = default) =>
        ExportSnapshot.RunAsync(_trip, _folder.FullName, _limits, minimap, _ => decision, consume, token);

    private static void CheckReleased(string path)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Fact]
    public async Task EditsAfterCaptureDoNotChangeFramesFontsOrCreditsAndNextJobSeesThem()
    {
        await PrepareAsync();
        var original = _trip.Output;
        var font = _trip.Theme.Current.TitleFont;
        var path = Managed(_trip.ReferenceAssetId);
        ExportSnapshot? expired = null;
        var first = ExportSnapshot.RunAsync(_trip, _folder.FullName, _limits, null, review =>
        {
            Assert.Equal("Trail credit", review.Source!.Attribution);
            Assert.Throws<IOException>(() => File.WriteAllText(path, "changed"));
            _trip.SetLabels(_trip.Labels with { Title = "Changed during review" });
            return ReviewDecision.ConfirmCommercialVideoRights;
        }, async (job, token) =>
        {
            expired = job;
            Assert.Same(original, job.Output);
            Assert.Equal(2, job.Assets.Length);
            var pixels = new byte[job.Size.ByteCount];
            var before = job.RenderIntro(0, pixels);
            var expected = pixels.ToArray();
            _trip.SetLayers(_trip.Layers with { ReferenceRoute = new(false, 100) });
            _trip.Theme.SetOverrides(new() { TitleFont = font with { SizePixels = 70 }, Background = new(5, 6, 7) });
            _trip.SetOutput(10, new(IntroResolution.UHD, 25, 1, 800, 600, ExportPreset.Default.Control));
            _trip.SetMargins(new(12, 6));
            var last = job.Evaluate(original.Timing.LastFrameIndex);
            Assert.Contains(last.Scene.Layers, item => item.Layer == MapLayer.ReferenceRoute);
            Assert.Contains(last.State.Foreground.OfType<MapText>(), label => label.Text == "Original" && label.Font == font);
            Assert.Equal("Trail credit", Assert.Single(last.State.Foreground.OfType<AttributionBlock>()).Text);
            Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Write).Dispose());
            var sidecars = await job.Credits.StageAsync(At("job.png"), token);
            Assert.Contains("Trail credit", await File.ReadAllTextAsync(sidecars.Text, token));
            var after = job.RenderIntro(0, pixels);
            Assert.Equal(before.Labels[0].Resolved.ToArray(), after.Labels[0].Resolved.ToArray());
            Assert.True(expected.AsSpan().SequenceEqual(pixels));
        });
        Assert.True(await first);
        Assert.Throws<ObjectDisposedException>(() => expired!.Evaluate(0));
        CheckReleased(path);
        Assert.True(await Run((job, _) =>
        {
            Assert.Single(job.Assets);
            Assert.Equal(new FrameSize(3840, 2160), job.Size);
            var next = job.Evaluate(0);
            Assert.Equal(new Rgba(5, 6, 7), next.Scene.Background);
            Assert.Empty(next.State.Foreground.OfType<AttributionBlock>());
            Assert.Contains(next.State.Foreground.OfType<MapText>(), text =>
                text.Text == "Changed during review" && text.Font.SizePixels == 70);
            return Task.CompletedTask;
        }));
    }

    [Fact]
    public async Task HidingDuringReviewExcludesTheSameLayerFromBothOutputs()
    {
        await PrepareAsync();
        Assert.True(await Run((job, _) =>
        {
            CheckReleased(Managed(_trip.ReferenceAssetId));
            Assert.Single(job.Credits.Layers);
            Assert.Single(job.Assets);
            var frame = job.Evaluate(1);
            Assert.DoesNotContain(frame.Scene.Layers, item => item.Layer == MapLayer.ReferenceRoute);
            Assert.Empty(frame.State.Foreground.OfType<AttributionBlock>());
            return Task.CompletedTask;
        }, ReviewDecision.HideLayer));
        Assert.True(_trip.Layers.ReferenceRoute.Visible);
        Assert.Empty(_trip.CommercialUse.Approvals);
    }

    [Fact]
    public async Task RejectionCancellationAndFailureReleaseEveryHandleAndTamperingStopsTheNextJob()
    {
        await PrepareAsync();
        string path = Managed(_trip.ReferenceAssetId);
        var recorded = Managed(_trip.RecordingAssetId);
        Assert.False(await Run((_, _) => throw new Exception(), ReviewDecision.Cancel));
        CheckReleased(path);
        CheckReleased(recorded);
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run((job, _) =>
        {
            cancellation.Cancel();
            job.Evaluate(0);
            return Task.CompletedTask;
        }, token: cancellation.Token));
        CheckReleased(path);
        CheckReleased(recorded);
        await Assert.ThrowsAsync<ArgumentException>(() => Run((job, _) =>
        {
            job.RenderIntro(0, new byte[4]);
            return Task.CompletedTask;
        }));
        CheckReleased(path);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(path, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => Run((_, _) => throw new Exception()));
        CheckReleased(recorded);
        CheckReleased(path);
    }

    [Fact]
    public async Task MinimapUsesSavedDimensionsAndVisitAndExcludesTheIntroIcon()
    {
        await PrepareAsync();
        var geometry = new RouteGeometry(_trip);
        var route = RouteOnlyMap.Prepare(geometry, geometry.GetBounds()!.Projection, _trip.Theme.Current, _trip.Layers)
            .LandmarkRoute(_trip);
        var landmark = _trip.AddLandmark("Point", route.AtDistance(100)[0].Occurrence, route);
        var map = new Minimap(Guid.NewGuid(), "Detail", 960, 720, landmark.Id, null) { Layout = MinimapLayout.Default };
        _trip.ApplyMinimap(map, null, route);
        await File.WriteAllTextAsync(At("icon.svg"),
            "<svg xmlns='http://www.w3.org/2000/svg' width='32' height='16'><rect width='32' height='16' fill='#008800'/></svg>");
        await new IconStore(_trip, _folder.FullName, _limits).ImportAsync(At("icon.svg"),
            new(false, "Artist", "Test", "Icon credit", "Video"), default);
        Assert.True(await Run((job, _) =>
        {
            _trip.EditLandmark(landmark, "Latest", landmark.Style);
            _trip.ApplyMinimap(map with { Width = 800 }, map, route);
            Assert.Equal(map.Size, job.Size);
            Assert.Equal(2, job.Assets.Length);
            var frame = job.Evaluate(0);
            Assert.Equal("Point", Assert.Single(frame.State.Foreground.OfType<MapText>()).Text);
            var pixels = new byte[job.Size.ByteCount];
            Assert.Throws<InvalidOperationException>(() => job.RenderIntro(0, pixels));
            job.RenderPng(0, pixels);
            Assert.Equal(0, PngAlphaTests.EncodeAndDecode(job.Size, pixels)[3]);
            Assert.Throws<ArgumentOutOfRangeException>(() => job.Evaluate(1));
            return Task.CompletedTask;
        }, minimap: map.Id));
        Assert.True(await Run((job, _) =>
        {
            var frame = job.Evaluate(0);
            Assert.NotNull(Assert.Single(frame.State.Foreground.OfType<ActivityMarker>()).Image);
            Assert.Contains("Icon credit", Assert.Single(frame.State.Foreground.OfType<AttributionBlock>()).Text);
            return Task.CompletedTask;
        }));
    }

    [Fact]
    public async Task ActiveJobKeepsTheOriginalRouteWhenRecordingIsReplaced()
    {
        await PrepareAsync();
        var previous = _trip.RecordingAssetId!.Value;
        string updated = (await File.ReadAllTextAsync(At("input.gpx"))).Replace("-74.994", "-74.990");
        await File.WriteAllTextAsync(At("replacement.gpx"), updated);
        var replacement = await new RecordingImporter().ImportAsync(At("replacement.gpx"), _folder.FullName,
            null, _limits, default);
        var plan = new RecordingReplacement(_trip, replacement.Recording, default);
        var oldEnd = default(VanstersMapStudio.Core.Geography.MapPoint);
        Assert.True(await Run((job, _) =>
        {
            var pixels = new byte[job.Size.ByteCount];
            var index = job.Output.Timing.LastFrameIndex;
            job.RenderIntro(index, pixels);
            var expected = pixels.ToArray();
            oldEnd = Assert.Single(job.Evaluate(index).State.Foreground.OfType<ActivityMarker>()).Position;
            _trip.ReplaceRecording(plan, [], replacement);
            Assert.Contains(job.Assets, item => item.Id == previous);
            Assert.DoesNotContain(job.Assets, item => item.Id == replacement.Asset.Id);
            job.RenderIntro(0, pixels);
            job.RenderIntro(index, pixels);
            Assert.True(expected.AsSpan().SequenceEqual(pixels));
            return Task.CompletedTask;
        }));
        Assert.True(await Run((job, _) =>
        {
            Assert.DoesNotContain(job.Assets, item => item.Id == previous);
            Assert.Contains(job.Assets, item => item.Id == replacement.Asset.Id);
            var last = job.Evaluate(job.Output.Timing.LastFrameIndex);
            Assert.NotEqual(oldEnd, Assert.Single(last.State.Foreground.OfType<ActivityMarker>()).Position);
            return Task.CompletedTask;
        }));
    }

    [Fact]
    public void FontSessionRejectsUseAfterDisposal()
    {
        using var session = new Direct2DFrameRenderer.FontSession();
        var font = new ThemeFont("Missing fixture family", 24);
        Assert.True(session.Measure("Trail", font).Substituted);
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Measure("Trail", font));
    }
}
