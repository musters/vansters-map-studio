using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class PngSequenceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("PNG sequence ");
    private readonly AdventureProject _trip = new("Trail", AdventureActivity.Hiking, "Walk", "North")
    {
        RouteSegments = [[new(-75.006, 46), new(-74.994, 46)]]
    };
    private readonly ExportViewModel _model;
    private static readonly ExportPrompts Prompts = new(_ => throw new InvalidOperationException(), _ => true,
        (_, _) => throw new InvalidOperationException());
    private string Root => _folder.FullName;
    private string Destination => Path.Combine(Root, _model.SequenceFolder);

    public PngSequenceTests()
    {
        _trip.SetIntroDuration(0.2m);
        _trip.SetLayers(_trip.Layers with { Background = new(false, 100) });
        var coordinator = new ExportCoordinator(() => new(), WindowsPng.EncodeAsync,
            _ => throw new InvalidOperationException("PNG export requested video tools."));
        _model = new(_trip, Root, 3, coordinator);
        _model.Selected = _model.Choices.Single(c => c.IsSequence);
    }

    public void Dispose() => _folder.Delete(true);

    private static byte[] Decode(string path)
    {
        using var input = File.OpenRead(path);
        var decoder = new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = Assert.Single(decoder.Frames);
        Assert.Equal(1920, frame.PixelWidth);
        Assert.Equal(1080, frame.PixelHeight);
        Assert.Equal(PixelFormats.Bgra32, frame.Format);
        var pixels = new byte[1920 * 1080 * 4];
        frame.CopyPixels(pixels, 1920 * 4, 0);
        return pixels;
    }

    [Fact]
    [Trait("Category", "EndToEndExport")]
    public async Task EveryFrameMatchesItsTimelineStillWithAlphaAndNoVideoTools()
    {
        _model.SequenceFolder = "For editing";
        _model.OpaqueWhite = true;
        _model.Uhd = true;
        _model.Frame = "-1";
        Assert.Contains("6 frames", _model.SequenceSummary);
        Assert.True(await _model.ExportAsync(Root, Prompts), _model.Status);
        Assert.Equal(ExportStage.Finished, _model.Progress!.Read().Stage);
        Assert.Equal(6, _model.Progress.Read().Rendered);
        var files = Directory.GetFileSystemEntries(Destination).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(6, files.Length);
        Assert.True(File.Exists(Destination + ".credits.txt"));
        Assert.True(File.Exists(Destination + ".credits.json"));
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Destination + ".manifest.json"));
        Assert.Equal("frame000001.png", doc.RootElement.GetProperty("FirstFile").GetString());
        Assert.Equal(6, doc.RootElement.GetProperty("Output").GetProperty("FrameCount").GetInt32());
        Assert.Equal(30, doc.RootElement.GetProperty("Intro").GetProperty("RateNumerator").GetInt32());
        _model.Selected = _model.Choices.Single(c => c.IsIntro);
        _model.OpaqueWhite = false;
        _model.Uhd = false;

        byte[]? first = null;
        bool changed = false;
        for (int i = 0; i < files.Length; i++)
        {
            Assert.Equal($"frame00000{i + 1}.png", Path.GetFileName(files[i]));
            var actual = Decode(files[i]);
            Assert.Equal(0, actual[3]);
            bool partial = false;
            for (int a = 3; a < actual.Length && !partial; a += 4)
                partial = actual[a] is > 0 and < 255;
            Assert.True(partial, $"Missing partial alpha at frame {i}.");
            first ??= actual;
            changed |= !actual.AsSpan().SequenceEqual(first);
            string still = Path.Combine(Root, $"still{i}.png");
            _model.Frame = i.ToString(CultureInfo.CurrentCulture);
            Assert.True(await _model.ExportAsync(still, Prompts), _model.Status);
            Assert.True(actual.AsSpan().SequenceEqual(Decode(still)), $"Wrong pixels at index {i}.");
        }
        Assert.True(changed);
    }

    [Fact]
    public async Task RejectsPathsAndPreservesPreviousSetOnCancel()
    {
        foreach (string invalid in new[] { "", ".", "..", @"..\other", "other/frames", Root, "x:", "name." })
        {
            _model.SequenceFolder = invalid;
            Assert.False(await _model.ExportAsync(Root, Prompts));
            Assert.Null(_model.Progress);
        }
        _model.SequenceFolder = "Opening";
        Directory.CreateDirectory(Destination);
        string old = Path.Combine(Destination, "frame000008.png");
        File.WriteAllText(old, "old");
        File.WriteAllText(Destination + ".credits.txt", "credit");
        Assert.False(await _model.ExportAsync(Root, Prompts with
        {
            ConfirmOverwrite = (request, _) =>
            {
                Assert.True(request.IncludesSequence);
                _model.Progress!.RequestCancel();
                return Task.FromResult(true);
            }
        }));
        Assert.Equal(ExportStage.Canceled, _model.Progress!.Read().Stage);
        Assert.True(_model.Ready);
        Assert.Equal(old, Assert.Single(Directory.GetFiles(Destination)));
        Assert.Equal("old", File.ReadAllText(old));
        Assert.Equal("credit", File.ReadAllText(Destination + ".credits.txt"));
        Assert.Equal(2, _folder.GetFileSystemInfos().Length);
    }

    [Fact]
    public async Task MixedFolderIsProtectedAndApprovedRetryReplacesOlderFrames()
    {
        Directory.CreateDirectory(Destination);
        string asset = Path.Combine(Destination, "notes.txt");
        string stale = Path.Combine(Destination, "frame000010.png");
        File.WriteAllText(asset, "keep");
        File.WriteAllText(stale, "old");
        int prompts = 0;
        var replace = Prompts with
        {
            ConfirmOverwrite = (request, _) =>
            {
                prompts++;
                Assert.True(request.IncludesSequence);
                Assert.Contains(_model.SequenceFolder, request.Names);
                return Task.FromResult(true);
            }
        };
        Assert.False(await _model.ExportAsync(Root, replace));
        Assert.Equal(0, prompts);
        Assert.Equal("keep", File.ReadAllText(asset));
        Assert.Equal("old", File.ReadAllText(stale));
        Assert.Single(_folder.GetFileSystemInfos());
        File.Move(asset, Path.Combine(Root, "notes.txt"));
        Assert.True(await _model.ExportAsync(Root, replace), _model.Status);
        Assert.Equal(1, prompts);
        Assert.False(File.Exists(stale));
        Assert.Equal(6, Directory.GetFiles(Destination).Length);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Root, "notes.txt")));
        Assert.Empty(_folder.GetDirectories(".vms-*.pending"));
    }

    [Fact]
    public void PaddingKeepsMillionthFrameInOrder()
    {
        Assert.Equal("frame0000001.png", PngOutputValidator.FrameName(0, 1000000));
        Assert.True(string.CompareOrdinal(PngOutputValidator.FrameName(999998, 1000000),
            PngOutputValidator.FrameName(999999, 1000000)) < 0);
    }
}
