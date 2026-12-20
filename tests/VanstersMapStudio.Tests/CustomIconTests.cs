using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class CustomIconTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Custom icon ");
    private readonly ResourceLimits _limits = new(new AppSettings());
    private readonly AdventureProject _trip = new("Icon", AdventureActivity.Hiking, "Trail", "Lake")
    {
        RouteSegments = [[new(-75.001, 0), new(-74.999, 0)]]
    };
    private static readonly IconRights Rights = new(false, "Artist", "Test licence", "Credit Artist", "Preview");
    private const string Svg = "<svg xmlns='http://www.w3.org/2000/svg' width='32' height='16'>";
    private string FileAt(string name) => Path.Combine(_folder.FullName, name);
    public void Dispose() => _folder.Delete(true);

    private string Png(int width = 16)
    {
        const int height = 8;
        var bytes = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width / 2; x++)
            {
                int index = (y * width + x) * 4;
                bytes[index + 2] = 255;
                bytes[index + 3] = 128;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgra32, null, bytes, width * 4)));
        string path = FileAt("art.png");
        using var output = File.Create(path);
        encoder.Save(output);
        return path;
    }

    [Fact]
    public async Task TransparentPngPreservesAlphaAspectAndRotationWithoutBuiltinBadge()
    {
        var store = new IconStore(_trip, _folder.FullName, _limits);
        var image = await store.ImportAsync(Png(), Rights, default);
        var size = new FrameSize(64, 64);
        var center = new MapPoint(500000, 0);
        var renderer = new Direct2DFrameRenderer();
        byte[] Draw(double rotation)
        {
            var pixels = new byte[size.ByteCount];
            var marker = new ActivityMarker(center, ActivityIcon.Vehicle, 32, new(255, 255, 0))
                { Image = image, RotationRadians = rotation };
            renderer.Render(new FrameScene(new(0, 0, 0, 0), []), new(center, 100), size, new(0, [marker]), pixels);
            return pixels;
        }
        int Alpha(int x, int y) => y * size.Stride + x * 4 + 3;
        var original = Draw(0);
        Assert.Equal(128, original[Alpha(24, 32)]);
        Assert.Equal(128, original[Alpha(24, 32) - 1]);
        Assert.Equal(0, original[Alpha(40, 32)]);
        Assert.Equal(0, original[Alpha(24, 20)]);
        var rotated = Draw(Math.PI / 2);
        Assert.Equal(128, rotated[Alpha(32, 20)]);
        Assert.Equal(0, rotated[Alpha(32, 40)]);
    }

    [Fact]
    public async Task SvgImportRecordsRightsAndReopensFromVerifiedManagedCopy()
    {
        string path = FileAt("Trip.vmsproj");
        string input = FileAt("art.svg");
        File.WriteAllText(input, Svg + "<rect width='8' height='8' fill='#fff'/>" +
            "<circle cx='12' cy='8' r='3' fill='#aa0011'/><polygon points='18,4 24,8 18,12'/></svg>");
        await new ProjectStorage().SaveAsync(_trip, path, _limits);
        using var shell = CompositionRoot.CreateLocal(FileAt("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false));
        using (var view = shell.CreateViewport())
        {
            await view.ResizeAsync(new(256, 128));
            await view.LoadAsync();
            await view.ImportIconAsync(input, Rights);
            Assert.Null(view.MarkerError);
            Assert.True(view.HasCustomIcon);
            var preview = view.Image;
            var selected = shell.Project!.IconAssetId;
            File.WriteAllText(input, "<!DOCTYPE svg [<!ENTITY bad 'boom'>]>" + Svg + "&bad;</svg>");
            await view.ImportIconAsync(input, Rights);
            Assert.Contains("VMS-IMPORT-", view.MarkerError);
            Assert.Same(preview, view.Image);
            Assert.Equal(selected, shell.Project.IconAssetId);
            Assert.Single(shell.Project.Assets);
            Assert.True(shell.HasUnsavedProject);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
        }
        File.Delete(input);
        Assert.True(await shell.OpenProjectAsync(path, () => false));
        var trip = shell.Project!;
        var asset = Assert.Single(trip.Assets.Values);
        Assert.Equal(AssetKind.Icon, asset.Kind);
        Assert.Equal(asset.Id, trip.IconAssetId);
        var source = trip.Sources.Find(asset.SourceId)!;
        Assert.Equal(SourceOrigin.ThirdParty, source.Origin);
        Assert.Equal(Rights.Licence, source.Licence);
        Assert.Equal(Rights.Credit, source.Attribution);
        Assert.Equal(Rights.Credit, SourceCredits.Capture(trip).Icon);
        Assert.Equal(Rights.PermittedUse, source.PermittedUse);
        Assert.Empty(trip.CommercialUse.Approvals);
        var store = new IconStore(trip, _folder.FullName, _limits);
        var image = await store.LoadAsync(asset.Id, default);
        Assert.Equal(255, image.PremultipliedBgra[3]);
        Assert.Equal(0, image.PremultipliedBgra[^1]);
        using var reader = CompositionRoot.CreateLocal(FileAt("App")).CreateMainWindowViewModel();
        Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
        using var snapshot = reader.CreateViewport();
        await snapshot.ResizeAsync(new(256, 128));
        await snapshot.LoadAsync();
        Assert.Contains("Artist", snapshot.IconStatus);
        Assert.Contains("overlaps attribution", snapshot.LabelWarning);
        await snapshot.ResizeAsync(new(960, 720));
        Assert.Null(snapshot.LabelWarning);
        await snapshot.ImportIconAsync(Png(), Rights);
        Assert.Single(reader.Project!.Assets);
        await snapshot.UseBuiltInAsync();
        Assert.True(snapshot.HasCustomIcon);
        File.WriteAllText(FileAt(asset.RelativePath), "changed");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync(asset.Id, default));
        using var reopened = shell.CreateViewport();
        await reopened.ResizeAsync(new(256, 128));
        await reopened.LoadAsync();
        Assert.Contains("unavailable", reopened.IconStatus);
        Assert.False(shell.HasUnsavedProject);
        await reopened.UseBuiltInAsync();
        Assert.Null(trip.IconAssetId);
        Assert.True(shell.HasUnsavedProject);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<image href='https://example.invalid/x'/>")]
    [InlineData("<circle r='3' onclick='x'/>")]
    [InlineData("<rect width='5' height='5' fill='url(#paint)'/>")]
    [InlineData("<rect width='NaN' height='10'/>")]
    [InlineData("<g><circle r='5'/></g>")]
    public async Task UnsafeOrUnsupportedSvgLeavesNoAsset(string shape)
    {
        var store = new IconStore(_trip, _folder.FullName, _limits);
        File.WriteAllText(FileAt("bad.svg"), Svg + shape + "</svg>");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(FileAt("bad.svg"), Rights, default));
        Assert.Empty(_trip.Sources.Records);
        Assert.False(Directory.Exists(FileAt("Assets")));
    }

    [Fact]
    public async Task RejectedReplacementsPreserveSelectionAndProvenance()
    {
        var store = new IconStore(_trip, _folder.FullName, _limits);
        string path = Png();
        await store.ImportAsync(path, Rights with { Original = true }, default);
        var selected = store.Selected;
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path, Rights with { Licence = " " }, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ImportAsync(path, Rights, new CancellationToken(true)));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(Png(1025), Rights, default));
        byte[] valid = File.ReadAllBytes(Png());
        File.WriteAllBytes(path, valid[..^4]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path, Rights, default));
        valid[^1] ^= 1;
        File.WriteAllBytes(path, valid);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path, Rights, default));
        using (var stream = File.Create(path)) stream.SetLength(4 * ResourceLimits.BytesPerMiB + 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path, Rights, default));
        Assert.Equal(selected, store.Selected);
        Assert.Equal(SourceOrigin.OriginalArtwork, Assert.Single(_trip.Sources.Records).Origin);
        Assert.Single(_trip.Assets);
        Assert.Single(Directory.EnumerateFiles(FileAt("Assets/Icons")));
    }
}
