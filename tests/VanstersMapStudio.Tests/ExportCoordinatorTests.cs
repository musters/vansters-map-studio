using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ExportCoordinatorTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Shared export ");
    private readonly AdventureProject _trip = new("Private", AdventureActivity.Hiking, "Trip", "North")
    {
        RouteSegments = [[new(-75.006, 46), new(-74.994, 46)]]
    };
    private readonly ExportProgress _progress = new();
    private string Root => _folder.FullName;
    private string Destination => Path.Combine(Root, "output");
    public void Dispose() => _folder.Delete(true);

    private async Task<ExportRequest> Prepare(OutputKind kind, string credit = "Trail credit")
    {
        Directory.CreateDirectory(Destination);
        _trip.SetOutput(0.2m, ExportPreset.Default);
        string source = Path.Combine(Root, "input.gpx");
        await File.WriteAllTextAsync(source, """
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
            <trk><trkseg><trkpt lon="-75.006" lat="46"/><trkpt lon="-74.994" lat="46"/></trkseg></trk></gpx>
            """);
        await new ReferenceRouteStore(_trip, Root, new ResourceLimits(new())).ImportAsync(source,
            CommercialUseTests.Sample() with { Attribution = credit }, default);
        _trip.ShowReference(_trip.ReferenceTerms!);
        Guid? id = null;
        if (kind == OutputKind.MinimapPng)
        {
            var geometry = new RouteGeometry(_trip);
            var route = RouteOnlyMap.Prepare(geometry, geometry.GetBounds()!.Projection, _trip.Theme.Current, _trip.Layers)
                .LandmarkRoute(_trip);
            var map = new Minimap(Guid.NewGuid(), "Panel", 960, 720, null, route.AtDistance(100)[0].Occurrence)
                { Layout = MinimapLayout.Default };
            _trip.ApplyMinimap(map, null, route);
            id = map.Id;
        }
        string name = kind switch { OutputKind.Video => "lake.mp4", OutputKind.PngSequence => "frames", _ => "lake.png" };
        return new(kind, Path.Combine(Destination, name), id, kind == OutputKind.IntroPng ? 3 : 0);
    }

    private static readonly string[] Suffixes = [".credits.txt", ".credits.json", ".manifest.json"];

    private static string Previous(ExportRequest request)
    {
        string media = request.Destination;
        if (request.Kind == OutputKind.PngSequence)
        {
            Directory.CreateDirectory(media);
            media = Path.Combine(media, "frame000001.png");
        }
        File.WriteAllText(media, "original");
        foreach (string suffix in Suffixes) File.WriteAllText(request.Destination + suffix, suffix);
        return media;
    }

    private sealed class Tools : IVideoToolProbe
    {
        public Task<VideoTools> CheckAsync(string ffmpegPath, string ffprobePath, CancellationToken token) =>
            Task.FromResult(new VideoTools(new("7", null), new("7", null)));
    }

    public static IEnumerable<object[]> Failures()
    {
        yield return [OutputKind.Video, "transparent"];
        yield return [OutputKind.Video, "unreadable"];
        foreach (var kind in Enum.GetValues<OutputKind>())
        foreach (string failure in new[] { "rights", "cancel", "invalid", "write" })
            yield return [kind, failure];
    }

    [EncoderTests.InstalledEncoderFact(Timeout = 60000)]
    public async Task VideoPublishesTheReviewedCreditWithTheEncodedFrames()
    {
        var request = await Prepare(OutputKind.Video);
        string ffmpeg = Environment.GetEnvironmentVariable("VMS_TEST_FFMPEG")!;
        var coordinator = new ExportCoordinator(() => new(ffmpeg), (_, _, _, _) => throw new InvalidOperationException(),
            settings => (new FFmpegEncoder(settings.FFmpegPath), OutputValidationTests.Tools(settings.FFmpegPath)));
        var result = await coordinator.ExportAsync(_trip, Root, request, new(
            _ => ReviewDecision.ConfirmCommercialVideoRights, _ => true,
            (_, _) => throw new InvalidOperationException()), _progress);
        Assert.True(result.Committed);
        Assert.Equal(6, _progress.Read().Rendered);
        Assert.Contains("Trail credit", File.ReadAllText(request.Destination + ".credits.txt"));
        using var doc = JsonDocument.Parse(File.ReadAllBytes(request.Destination + ".manifest.json"));
        Assert.Single(doc.RootElement.GetProperty("Sources").EnumerateArray());
        Assert.Equal(4, Directory.GetFileSystemEntries(Destination).Length);
    }

    [Theory(Timeout = 30000)]
    [MemberData(nameof(Failures))]
    public async Task FailureNeverPublishesOrPromptsForOverwrite(OutputKind kind, string failure)
    {
        string credit = failure == "unreadable" ? "Trail \U0010FFFF" : "Trail credit";
        var request = await Prepare(kind, credit);
        if (failure == "transparent") _trip.SetLayers(_trip.Layers with { Background = new(false, 100) });
        string previous = Previous(request);
        int calls = 0, reviews = 0;
        var coordinator = new ExportCoordinator(() => new(), Encode, _ =>
        {
            Assert.Equal(OutputKind.Video, kind);
            string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var probe = new Tools();
            return (new FFmpegEncoder(shell, start =>
            {
                calls++;
                start.Environment["STAGE"] = start.ArgumentList[^1];
                start.ArgumentList.Clear();
                string script = """
                    [IO.File]::WriteAllText($env:STAGE, 'invalid')
                    [Console]::OpenStandardInput().CopyTo([IO.Stream]::Null)
                    """ + (failure == "write" ? "; exit 9" : "; 'frame=6'");
                foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
                    start.ArgumentList.Add(arg);
                if (failure == "cancel") _progress.RequestCancel();
            }, probe), new VideoOutputValidator(new(), probe, null));
        });

        async ValueTask Encode(Stream output, FrameSize size, ReadOnlyMemory<byte> pixels, CancellationToken token)
        {
            calls++;
            await output.WriteAsync("invalid"u8.ToArray(), token);
            if (failure == "cancel") _progress.RequestCancel();
            if (failure == "write") throw new IOException("Disk full");
        }

        var job = coordinator.ExportAsync(_trip, Root, request, new(review =>
        {
            reviews++;
            Assert.Equal(credit, review.Source!.Attribution);
            return failure == "rights" ? ReviewDecision.Cancel : ReviewDecision.ConfirmCommercialVideoRights;
        }, _ => true, (_, _) => throw new InvalidOperationException("Unexpected overwrite prompt.")), _progress);
        switch (failure)
        {
            case "rights":
                Assert.False((await job).Committed);
                Assert.Equal(ExportStage.Stopped, _progress.Read().Stage);
                break;
            case "cancel":
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
                Assert.Equal(ExportStage.Canceled, _progress.Read().Stage);
                break;
            case "unreadable":
                await Assert.ThrowsAsync<AttributionException>(() => job);
                Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
                break;
            case "transparent":
                var error = await Assert.ThrowsAsync<InvalidDataException>(() => job);
                Assert.Contains("opaque", error.Message);
                Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
                break;
            case "invalid":
                await Assert.ThrowsAsync<InvalidDataException>(() => job);
                Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
                break;
            default:
                await Assert.ThrowsAnyAsync<IOException>(() => job);
                Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
                break;
        }
        Assert.Equal(1, reviews);
        if (failure == "rights") Assert.Equal(0, calls);
        else if (failure is not ("transparent" or "unreadable")) Assert.True(calls > 0);
        Assert.False(_progress.Read().IsBusy);
        Assert.Equal("original", File.ReadAllText(previous));
        foreach (string suffix in Suffixes) Assert.Equal(suffix, File.ReadAllText(request.Destination + suffix));
        Assert.Equal(4, Directory.GetFileSystemEntries(Destination).Length);
    }

    private static ValueTask EncodePngFrame(Stream output, FrameSize size, ReadOnlyMemory<byte> pixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        OutputValidationTests.Save(output, size, pixels.ToArray());
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(OutputKind.IntroPng)]
    [InlineData(OutputKind.MinimapPng)]
    [InlineData(OutputKind.PngSequence)]
    public async Task NativePngPublishesReviewedCreditsOnlyAfterValidation(OutputKind kind)
    {
        var request = await Prepare(kind);
        string previous = Previous(request);
        var coordinator = new ExportCoordinator(() => new(), EncodePngFrame, _ => throw new InvalidOperationException());
        bool asked = false;
        var result = await coordinator.ExportAsync(_trip, Root, request,
            new(_ => ReviewDecision.ConfirmCommercialVideoRights, _ => true, (overwrite, _) =>
            {
                Assert.Equal(ExportStage.Finishing, _progress.Read().Stage);
                Assert.Equal("original", File.ReadAllText(previous));
                Assert.Equal(4, overwrite.Names.Count);
                _trip.SetOutput(10, ExportPreset.Default);
                asked = true;
                return Task.FromResult(true);
            }), _progress);
        Assert.True(asked);
        Assert.True(result.Committed);
        Assert.Equal(ExportStage.Finished, _progress.Read().Stage);
        Assert.Equal(kind == OutputKind.PngSequence ? 6 : 1, _progress.Read().Rendered);
        Assert.Contains("Trail credit", File.ReadAllText(request.Destination + ".credits.txt"));
        using var doc = JsonDocument.Parse(File.ReadAllBytes(request.Destination + ".manifest.json"));
        var output = doc.RootElement.GetProperty("Output");
        Assert.Equal(request.FrameIndex, output.GetProperty("FirstFrameIndex").GetInt32());
        Assert.Equal(_progress.Read().Rendered, output.GetProperty("FrameCount").GetInt32());
        Assert.Single(doc.RootElement.GetProperty("Sources").EnumerateArray());
        Assert.Equal(4, Directory.GetFileSystemEntries(Destination).Length);
    }

    [Theory]
    [InlineData(OutputKind.MinimapPng)]
    [InlineData(OutputKind.PngSequence)]
    [InlineData(OutputKind.IntroPng)]
    public async Task HidingDuringReviewRemovesOnlyTheExportedReference(OutputKind kind)
    {
        var request = await Prepare(kind, "Unrenderable \U0010FFFF");
        var coordinator = new ExportCoordinator(() => new(), EncodePngFrame, _ => throw new InvalidOperationException());
        var result = await coordinator.ExportAsync(_trip, Root, request,
            new(_ => ReviewDecision.HideLayer, _ => true, (_, _) => throw new InvalidOperationException()), _progress);
        Assert.True(result.Committed);
        Assert.True(_trip.Layers.ReferenceRoute.Visible);
        Assert.Empty(_trip.CommercialUse.Approvals);
        Assert.DoesNotContain("Unrenderable", File.ReadAllText(request.Destination + ".credits.txt"));
        using var credits = JsonDocument.Parse(File.ReadAllBytes(request.Destination + ".credits.json"));
        Assert.Equal(0, credits.RootElement.GetProperty("Sources").GetArrayLength());
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(request.Destination + ".manifest.json"));
        Assert.Equal(0, manifest.RootElement.GetProperty("Sources").GetArrayLength());
        Assert.False(manifest.RootElement.GetProperty("Composition").GetProperty("Layers")
            .GetProperty("ReferenceRoute").GetProperty("Visible").GetBoolean());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("changed")]
    [InlineData("locked")]
    public async Task UnverifiedVisibleAssetIsNamedAndBlockedUntilExplicitlyHidden(string issue)
    {
        var request = await Prepare(OutputKind.IntroPng);
        string path = Path.Combine(Root, _trip.Assets[_trip.ReferenceAssetId!.Value].RelativePath);
        if (issue == "missing") File.Delete(path);
        if (issue == "changed") File.AppendAllText(path, "changed");
        using var locked = issue == "locked" ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        var coordinator = new ExportCoordinator(() => new(), EncodePngFrame);
        var prompts = new ExportPrompts(_ => throw new InvalidOperationException(), _ => true,
            (_, _) => throw new InvalidOperationException());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            coordinator.ExportAsync(_trip, Root, request, prompts, _progress));
        Assert.Contains("Reference GPX", error.Message);
        Assert.DoesNotContain(Root, error.ToString());
        Assert.Empty(Directory.GetFileSystemEntries(Destination));
        _trip.SetLayers(_trip.Layers with { ReferenceRoute = new(false, 100) });
        Assert.True((await coordinator.ExportAsync(_trip, Root, request, prompts, new())).Committed);
    }

    [Theory]
    [InlineData(OutputKind.PngSequence)]
    [InlineData(OutputKind.IntroPng)]
    public async Task LockedManifestReversesCreditReplacement(OutputKind kind)
    {
        var request = await Prepare(kind);
        string previous = Previous(request);
        using var locked = File.OpenRead(request.Destination + ".manifest.json");
        var coordinator = new ExportCoordinator(() => new(), EncodePngFrame);
        bool asked = false;
        await Assert.ThrowsAnyAsync<IOException>(() => coordinator.ExportAsync(_trip, Root, request,
            new(_ => ReviewDecision.ConfirmCommercialVideoRights, _ => true, (_, _) =>
            {
                asked = true;
                return Task.FromResult(true);
            }), _progress));
        Assert.True(asked);
        Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
        Assert.Equal("original", File.ReadAllText(previous));
        foreach (string suffix in Suffixes) Assert.Equal(suffix, File.ReadAllText(request.Destination + suffix));
        Assert.Equal(4, Directory.GetFileSystemEntries(Destination).Length);
    }

    [Fact]
    public async Task DecliningLargeSequencePreventsSourceReviewAndWriting()
    {
        var request = await Prepare(OutputKind.PngSequence);
        _trip.SetOutput(15, ExportPreset.Default);
        var coordinator = new ExportCoordinator(() => new(), (_, _, _, _) => throw new InvalidOperationException());
        bool asked = false;
        Assert.False((await coordinator.ExportAsync(_trip, Root, request,
            new(_ => throw new InvalidOperationException(), estimate =>
            {
                Assert.Equal(450, estimate.FrameCount);
                Assert.Equal(FrameStream.BufferCount, estimate.Buffers);
                asked = true;
                return false;
            }, (_, _) => throw new InvalidOperationException()), _progress)).Committed);
        Assert.True(asked);
        Assert.Equal(ExportStage.Stopped, _progress.Read().Stage);
        Assert.Empty(Directory.GetFileSystemEntries(Destination));
    }

    [Fact]
    public async Task StaleMinimapSelectionCannotFallBackToAnIntro()
    {
        var request = await Prepare(OutputKind.MinimapPng);
        var coordinator = new ExportCoordinator(() => new(), EncodePngFrame);
        await Assert.ThrowsAsync<InvalidDataException>(() => coordinator.ExportAsync(_trip, Root,
            request with { MinimapId = Guid.NewGuid() }, new(_ => throw new InvalidOperationException(),
                _ => true, (_, _) => throw new InvalidOperationException()), _progress));
        Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
        Assert.Empty(Directory.GetFileSystemEntries(Destination));
    }

    [Theory]
    [InlineData(OutputKind.MinimapPng)]
    [InlineData(OutputKind.IntroPng)]
    public async Task UnreadableCreditCannotPublish(OutputKind kind)
    {
        var request = await Prepare(kind, "Trail \U0010FFFF");
        var coordinator = CompositionRoot.CreateDefault().CreateExportCoordinator(EncodePngFrame);
        await Assert.ThrowsAsync<AttributionException>(() => coordinator.ExportAsync(_trip, Root, request,
            new(_ => ReviewDecision.ConfirmCommercialVideoRights, _ => true,
                (_, _) => throw new InvalidOperationException()), _progress));
        Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
        Assert.Empty(Directory.GetFileSystemEntries(Destination));
    }
}
