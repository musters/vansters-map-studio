using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class FontResolutionTests
{
    private const string Missing = "VMS Missing Fixture 61B85219";
    private const string Title = "Private Ridge";
    private const string Unsupported = "\U0010FFFF";
    private static readonly ThemeFont Request = new(Missing, 24) { Fallbacks = ["Also absent", "Arial", "Segoe UI"] };
    private readonly Direct2DFrameRenderer _renderer = new();

    [Fact]
    public void MissingFamilyUsesFirstInstalledChoiceAndRemeasures()
    {
        var result = _renderer.Measure(Title, Request);
        Assert.True(result.MissingFamily);
        Assert.False(result.GlyphFallback);
        Assert.Empty(result.UnsupportedCodePoints);
        var face = Assert.Single(result.Resolved);
        Assert.Equal("Arial", face.Family);
        Assert.NotEmpty(face.Face);
        Assert.NotNull(face.Version);
        Assert.NotEmpty(face.UsageRights);
        var direct = _renderer.Measure(Title, new("Arial", 24));
        Assert.False(direct.Substituted);
        Assert.Equal(direct.WidthPixels, result.WidthPixels);
        Assert.Equal(direct.HeightPixels, result.HeightPixels);
        var reordered = _renderer.Measure(Title, Request with { Fallbacks = ["Segoe UI", "Arial"] });
        Assert.Equal("Segoe UI", Assert.Single(reordered.Resolved).Family);
        Assert.NotEqual(result.WidthPixels, reordered.WidthPixels);
        Assert.True(result.WidthPixels > 0 && result.HeightPixels > 0);
        Assert.Equal(64, Assert.Single(reordered.Resolved).LicenceSha256?.Length);
    }

    [Fact]
    public void SupplementaryGlyphUsesAnExplicitFallbackOrReportsOneCodePoint()
    {
        const string text = "A\U0001F600e\u0301";
        ThemeFont font = new("Arial", 24) { Fallbacks = ["Segoe UI Emoji"] };
        var result = _renderer.Measure(text, font);
        Assert.False(result.MissingFamily);
        Assert.True(result.GlyphFallback);
        Assert.Empty(result.UnsupportedCodePoints);
        Assert.Equal(new[] { "Arial", "Segoe UI Emoji" }, result.Resolved.Select(f => f.Family));
        Assert.Equal(new FontRun[] { new(0, 1, 0), new(1, 2, 1), new(3, 2, 0) }, result.Runs.ToArray());
        var limited = _renderer.Measure(text, font with { Fallbacks = [] });
        Assert.Equal(0x1F600, Assert.Single(limited.UnsupportedCodePoints));
        Assert.Single(limited.Resolved);
        Assert.NotEqual(result.WidthPixels, limited.WidthPixels);
    }

    [Fact]
    public void PreviewAndDecodedPngUseIdenticalLayoutsAndRecordOnlyFontEvidence()
    {
        var size = new FrameSize(480, 120);
        var camera = new FrameCamera(default, 1);
        var color = new Rgba(255, 255, 255);
        var label = new MapText(new(-220, 52), Title, Request, color);
        var scene = new FrameScene(new(20, 24, 23), [label]);
        var state = new FrameState(12, [new MapText(new(-220, 10), "A\U0001F600" + Unsupported,
            new ThemeFont("Arial", 28) { Fallbacks = ["Segoe UI Emoji"] }, color)]);
        var preview = PreviewBitmap.Render(_renderer, scene, camera, size, state, out var fonts);
        byte[] displayed = new byte[size.ByteCount];
        preview.CopyPixels(displayed, size.Stride, 0);
        byte[] pixels = new byte[size.ByteCount];
        var manifest = PngPixels.RenderStraightBgra(_renderer, scene, camera, size, state, pixels);
        Assert.Equal(displayed, PngAlphaTests.EncodeAndDecode(size, pixels));
        string json = JsonSerializer.Serialize(manifest);
        Assert.Equal(JsonSerializer.Serialize(fonts), json);
        Assert.DoesNotContain(Title, json);
        Assert.DoesNotContain("LicenceDescription", json);
        var entries = JsonSerializer.Deserialize<FontManifest>(json)!.Labels;
        Assert.Equal(2, entries.Length);
        Assert.Equal(Request, entries[0].Requested);
        Assert.True(entries[0].MissingFamily);
        Assert.Equal("Arial", Assert.Single(entries[0].Resolved).Family);
        Assert.Equal(_renderer.Measure(Title, Request).WidthPixels, entries[0].WidthPixels);
        Assert.True(entries[1].GlyphFallback);
        Assert.Equal(new FontRun(1, 2, 1), entries[1].Runs[1]);
        Assert.Equal(0x10FFFF, Assert.Single(entries[1].UnsupportedCodePoints));
        // A substitute must produce the same actual ink as a direct request for that face.
        var direct = scene with { Layers = [label with { Font = new("Arial", 24) }] };
        _renderer.Render(direct, camera, size, state, pixels);
        Assert.Equal(displayed, pixels);
        Assert.Contains((byte)255, displayed.Where((_, i) => i % 4 == 0 && i < 48 * size.Stride));
    }

    [Fact]
    public void FirstElementCanUseAFallbackWithoutAddingAnUnusedFace()
    {
        var request = new ThemeFont("Arial", 24) { Fallbacks = ["arial", "Segoe UI Emoji"] };
        var result = _renderer.Measure("\U0001F600", request);
        Assert.True(result.GlyphFallback);
        Assert.Equal("Segoe UI Emoji", Assert.Single(result.Resolved).Family);
        Assert.Equal(new FontRun(0, 2, 0), Assert.Single(result.Runs));
        var direct = _renderer.Measure("\U0001F600", new ThemeFont("Segoe UI Emoji", 24));
        Assert.Equal(direct.WidthPixels, result.WidthPixels);
    }

    [Fact]
    public void InvalidRequestsFailWithoutPublishingPixelsOrChangingTheme()
    {
        Assert.Throws<OperationCanceledException>(() => _renderer.Measure(Title, Request, new CancellationToken(true)));
        Assert.Throws<ArgumentException>(() => _renderer.Measure(new string('a', 4097), Request));
        var theme = ProjectTheme.CreateDefault();
        var original = theme.Current;
        foreach (string bad in new[] { " ", @"C:\Private\Font.ttf", "A\0B", "../file" })
            Assert.Throws<ArgumentException>(() => theme.SetOverrides(new() { LabelFont = Request with { Fallbacks = [bad] } }));
        Assert.Same(original, theme.Current);
        var size = new FrameSize(32, 32);
        byte[] pixels = new byte[size.ByteCount];
        var scene = new FrameScene(new(255, 255, 255), [new MapText(default, Title, Request with { Fallbacks = [] }, default)]);
        Assert.Throws<InvalidOperationException>(() => _renderer.Render(scene, new(default, 1), size, new(0, []), pixels));
        Assert.All(pixels, b => Assert.Equal(0, b));
        Assert.False(_renderer.Measure(Title, original.TitleFont).Substituted);
    }

    [Fact]
    public async Task ReopeningRetainsRequestWithoutCopyingFontsOrDirtyingProject()
    {
        var folder = Directory.CreateTempSubdirectory("VmsFont");
        try
        {
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            var project = new AdventureProject("Trip", AdventureActivity.Hiking, Title, "Ontario");
            project.Theme.SetOverrides(new() { TitleFont = Request });
            await new ProjectStorage().SaveAsync(project, path, new ResourceLimits(new AppSettings()));
            byte[] before = await File.ReadAllBytesAsync(path);
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            var review = shell.FontReview!;
            await review.Completion;
            Assert.Contains(Missing, review.Warning);
            Assert.Contains("Arial", review.Details);
            Assert.Equal(Request, shell.Project!.Theme.Current.TitleFont);
            Assert.False(shell.HasUnsavedProject);
            Assert.Equal(before, await File.ReadAllBytesAsync(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.FullName, "*", SearchOption.AllDirectories)));
            shell.Project.Theme.SetOverrides(new() { TitleFont = Request, RouteWidthPixels = 12 });
            Assert.Same(review, shell.FontReview);
            shell.Project.Theme.SetOverrides(new());
            await shell.FontReview!.Completion;
            Assert.Null(shell.FontReview.Warning);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ProjectSummaryShowsMissingFamilyAndUnsupportedGlyph()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var model = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
                var window = new MainWindow(model);
                try
                {
                    Assert.True(model.CreateProject(new NewProjectViewModel
                        { Name = "Trip", Title = Title, Region = "Ontario" + Unsupported }, () => false));
                    model.Project!.Theme.SetOverrides(new() { TitleFont = Request });
                    var wait = new DispatcherFrame();
                    _ = model.FontReview!.Completion.ContinueWith(_ => wait.Continue = false, TaskScheduler.Default);
                    Dispatcher.PushFrame(wait);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var warning = Assert.IsType<TextBlock>(window.FindName("FontWarning"));
                    Assert.Equal(Visibility.Visible, warning.Visibility);
                    Assert.Contains(Missing, warning.Text);
                    Assert.Contains("Arial", warning.Text);
                    Assert.Contains("Region", warning.Text);
                    Assert.Contains("U+10FFFF", warning.Text);
                    Assert.Contains("Segoe UI", Assert.IsType<TextBlock>(window.FindName("FontDetails")).Text);
                }
                finally { window.Close(); }
            }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }
}
