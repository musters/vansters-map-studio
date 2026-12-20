using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;

namespace VanstersMapStudio;

// Job metadata deliberately omits local paths.
public sealed record ExportAssetIdentity(Guid Id, AssetKind Kind, Guid SourceId, string Sha256);

// A job borrows this view only for the duration of the awaited consumer.
public sealed class ExportSnapshot
{
    private const string Recording = "Recorded GPX", Terrain = "Offline map", Reference = "Reference GPX",
        Icon = "Activity icon";
    private readonly IFrameRenderer _renderer;
    private readonly CancellationToken _token;
    private readonly ExportProgress _progress;
    private readonly ResourceLimits _limits;
    private readonly JsonElement _composition;
    private ExportManifest? _manifest;
    private readonly AttributionBlock? _introCredit;
    private int _publishing;
    private Publication? _publication;
    private Func<int, CancellationToken, EvaluatedFrame>? _evaluate;

    public ProjectOutput Output { get; }
    public OutputPreflight Preflight { get; }
    public FrameSize Size => Preflight.Size;
    public Guid? MinimapId { get; }
    internal bool OpaqueWhite { get; private set; }
    public AttributionManifest Credits { get; }
    public ImmutableArray<ExportAssetIdentity> Assets { get; }

    private ExportSnapshot(AdventureProject copy, OutputPreflight preflight, ResourceLimits limits, Minimap? minimap, AttributionManifest credits,
        ImmutableArray<ExportAssetIdentity> assets, IFrameRenderer renderer, ExportProgress progress, CancellationToken token,
        Func<int, CancellationToken, EvaluatedFrame> evaluate)
    {
        Output = copy.Output;
        MinimapId = minimap == null ? null : copy.Minimaps.FirstOrDefault(item => item.Id == minimap.Id)?.Id;
        _composition = ExportManifest.Capture(copy, minimap, MinimapId);
        Preflight = preflight;
        _limits = limits;
        if (minimap == null)
            _introCredit = SourceCredits.Capture(copy).ForFrame(copy.Layers, copy.IconAssetId != null,
                copy.Margins, copy.Theme.Current.LabelFont);
        Credits = credits;
        Assets = assets;
        _renderer = renderer;
        _progress = progress;
        _token = token;
        _evaluate = evaluate;
    }

    public EvaluatedFrame Evaluate(int index) => Evaluate(index, _token);

    private EvaluatedFrame Evaluate(int index, CancellationToken token)
    {
        var evaluate = Volatile.Read(ref _evaluate) ?? throw new ObjectDisposedException(nameof(ExportSnapshot));
        token.ThrowIfCancellationRequested();
        return evaluate(index, token);
    }

    public FontManifest RenderPng(int index, Span<byte> pixels) => RenderPng(index, pixels, _token);

    private FontManifest RenderPng(int index, Span<byte> pixels, CancellationToken token)
    {
        if (Preflight.Kind == OutputKind.Video) throw new InvalidOperationException("Check PNG dimensions before rendering PNG.");
        var frame = Evaluate(index, token);
        var fonts = PngPixels.RenderStraightBgra(_renderer, frame.Scene, frame.Camera, frame.Size, frame.State, pixels, token, OpaqueWhite);
        token.ThrowIfCancellationRequested();
        return FinishFrame(index, frame, fonts);
    }

    public FontManifest RenderIntro(int index, Span<byte> pixels) => RenderIntro(index, pixels, _token);

    private FontManifest RenderIntro(int index, Span<byte> pixels, CancellationToken token)
    {
        if (Preflight.Kind != OutputKind.Video) throw new InvalidOperationException("Use PNG rendering for this output.");
        var frame = Evaluate(index, token);
        var fonts = _renderer.Render(frame.Scene, frame.Camera, frame.Size, frame.State, pixels, token);
        int stride = Size.Stride;
        for (int row = 0; row < Size.Height; row++)
        {
            token.ThrowIfCancellationRequested();
            int start = row * stride;
            for (int i = start + 3; i < start + stride; i += FrameSize.BytesPerPixel)
                if (pixels[i] != byte.MaxValue)
                    throw new InvalidDataException("Video requires an opaque background. Enable it at full opacity.");
        }
        token.ThrowIfCancellationRequested();
        return FinishFrame(index, frame, fonts);
    }

    private FontManifest FinishFrame(int index, EvaluatedFrame frame, FontManifest fonts)
    {
        if (_introCredit != null)
        {
            var blocks = frame.State.Foreground.OfType<AttributionBlock>();
            if (!blocks.SequenceEqual([_introCredit]))
                throw new AttributionException("Required source attribution differs from the reviewed layers.");
            PngPixels.ValidateInk(fonts, _introCredit.Margins.Title(Size));
        }
        _manifest?.Record(index, fonts);
        _progress.Rendered(index);
        return fonts;
    }

    public async Task StreamVideoAsync(IVideoEncoder encoder, string stagedPath)
    {
        CheckStream(OutputKind.Video);
        if (_manifest != null) await _manifest.CheckEncoderAsync(encoder, _token).ConfigureAwait(false);
        await FrameStream.EncodeAsync(Output.Video, (index, pixels, token) => RenderIntro(index, pixels, token),
            encoder, stagedPath, _token).ConfigureAwait(false);
    }

    public Task StreamPngSequenceAsync(PngFrameWriter write)
    {
        CheckStream(OutputKind.PngSequence);
        return FrameStream.WritePngSequenceAsync(Size, Preflight.FrameCount,
            (index, pixels, token) => RenderPng(index, pixels, token), write, _token);
    }

    internal async Task<Publication> PublishAsync(string destination,
        Func<string, CancellationToken, Task> write, Func<OverwriteRequest, CancellationToken, Task<bool>> confirm,
        VideoOutputValidator? video = null, int stillIndex = 0)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _evaluate) == null, this);
        if (Interlocked.Exchange(ref _publishing, 1) != 0)
            throw new InvalidOperationException("Use one destination per job.");
        if (Preflight.Kind == OutputKind.Video && video == null)
            throw new InvalidOperationException("Configure FFmpeg and ffprobe for video validation.");
        _publication = await new AtomicOutput().PublishAsync(destination, Preflight.Kind, Credits,
            WriteAsync, ValidateAsync, confirm, _token).ConfigureAwait(false);

        async Task WriteAsync(string path, CancellationToken token)
        {
            await using var file = new FileStream(path + AtomicOutput.ManifestSuffix, FileMode.CreateNew,
                FileAccess.Write, FileShare.None);
            using var json = new Utf8JsonWriter(file);
            int first = Preflight.Kind == OutputKind.IntroPng ? stillIndex : 0;
            var manifest = new ExportManifest(json, first, Preflight.FrameCount);
            await manifest.BeginAsync(this, path, _composition, token).ConfigureAwait(false);
            _manifest = manifest;
            try { await write(path, token).ConfigureAwait(false); }
            finally { _manifest = null; }
            token.ThrowIfCancellationRequested();
            manifest.Finish(this);
        }

        Task ValidateAsync(string path, CancellationToken token) => Preflight.Kind == OutputKind.Video
            ? video!.ValidateAsync(path, Output.Video, (index, pixels, stop) => RenderIntro(index, pixels, stop), token)
            : PngOutputValidator.ValidateAsync(path, Size, _limits, (index, pixels, stop) => RenderPng(index, pixels, stop),
                Preflight.Kind == OutputKind.PngSequence ? Preflight.FrameCount : null, stillIndex, token);
        return _publication;
    }

    // Only this job's scratch directory is disposable. A consumer must await all
    // writes, validation and any publication before returning.
    public async Task WithTemporaryOutputAsync(string folder, Func<string, CancellationToken, Task> use)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _evaluate) == null, this);
        ArgumentNullException.ThrowIfNull(use);
        _token.ThrowIfCancellationRequested();
        string root = Path.GetFullPath(folder);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Select an existing output folder.");
        string scratch = Path.Combine(root, $".vms-{Guid.NewGuid():N}.tmp");
        if (Path.Exists(scratch)) throw new IOException("Cannot reserve temporary output.");
        Directory.CreateDirectory(scratch);
        try
        {
            _token.ThrowIfCancellationRequested();
            await use(scratch, _token).ConfigureAwait(false);
            _token.ThrowIfCancellationRequested();
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); }
            catch (DirectoryNotFoundException) { } // The whole sequence directory was moved.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new IOException("Unable to remove temporary export files. Check the output folder.");
            }
        }
    }

    private void CheckStream(OutputKind kind)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _evaluate) == null, this);
        if (Preflight.Kind != kind || Preflight.Buffers < FrameStream.BufferCount)
            throw new InvalidOperationException("Check the output format and streaming buffer count before rendering.");
    }

    internal static Task<bool> RunAsync(AdventureProject project, string folder, ResourceLimits limits,
        Guid? minimapId, Func<LicenceReview, ReviewDecision> ask,
        Func<ExportSnapshot, CancellationToken, Task> consume, CancellationToken token = default,
        OutputKind? kind = null, string? outputFolder = null, Func<OutputPreflight, bool>? confirmLarge = null,
        int? buffers = null, ExportProgress? progress = null, StillOptions? still = null)
    {
        progress ??= new();
        return progress.TrackAsync(token, stop => RunCoreAsync(project, folder, limits, minimapId, ask, consume,
            stop, kind, outputFolder, confirmLarge, buffers, progress, still));
    }

    private static async Task<bool> RunCoreAsync(AdventureProject project, string folder, ResourceLimits limits,
        Guid? minimapId, Func<LicenceReview, ReviewDecision> ask,
        Func<ExportSnapshot, CancellationToken, Task> consume, CancellationToken token,
        OutputKind? kind, string? outputFolder, Func<OutputPreflight, bool>? confirmLarge,
        int? buffers, ExportProgress progress, StillOptions? still)
    {
        token.ThrowIfCancellationRequested();
        var copy = project.CopyForRendering();
        Minimap? minimap = minimapId is Guid id
            ? copy.Minimaps.FirstOrDefault(item => item.Id == id) ??
                throw new InvalidDataException("Select an existing minimap before exporting.")
            : null;
        var format = kind ?? (minimap == null ? OutputKind.Video : OutputKind.MinimapPng);
        if (still != null)
        {
            if (format == OutputKind.IntroPng && still.LandmarkId == null && minimap == null)
            {
                var current = copy.Output.Preset;
                var resolution = still.Size switch
                {
                    { Width: 1920, Height: 1080 } => IntroResolution.HD,
                    { Width: 3840, Height: 2160 } => IntroResolution.UHD,
                    _ => throw new InvalidDataException("Select HD or UHD for the intro frame.")
                };
                copy.SetOutput(copy.Output.Timing.Seconds, new ExportPreset(resolution, current.RateNumerator,
                    current.RateDenominator, current.MinimapWidth, current.MinimapHeight, current.Control));
            }
            else if (format == OutputKind.MinimapPng)
            {
                if (still.LandmarkId is Guid landmarkId && minimap == null)
                {
                    var landmark = copy.Landmarks.FirstOrDefault(item => item.Id == landmarkId)
                        ?? throw new InvalidDataException("Select an existing landmark visit.");
                    minimap = new Minimap(Guid.NewGuid(), landmark.Name, still.Size.Width, still.Size.Height,
                        landmarkId, null) { Layout = MinimapLayout.Default };
                }
                else if (minimap != null && still.LandmarkId == null)
                    minimap = minimap with { Width = still.Size.Width, Height = still.Size.Height };
                else throw new InvalidDataException("Choose one minimap or landmark visit.");
                minimap.ValidateSettings();
            }
            else throw new InvalidDataException("Choose a single intro frame or minimap for still settings.");
        }
        if ((format == OutputKind.MinimapPng) != (minimap != null))
            throw new InvalidDataException("Select a minimap only for minimap PNG output.");
        var capacity = await Task.Run(() => new OutputCapacity(AvailableResources.MemoryBytes(),
            AvailableResources.DiskBytes(outputFolder ?? folder)), token);
        token.ThrowIfCancellationRequested();
        var preflight = new OutputPreflight(copy.Output, format, minimap?.Size ?? copy.Output.Preset.IntroSize,
            limits, capacity, buffers);
        progress.Prepare(preflight.FrameCount);
        if (!preflight.Warnings.IsEmpty)
        {
            if (confirmLarge == null)
                throw new ResourceCapacityException("Review the output size before continuing. " + string.Join(" ", preflight.Warnings));
            bool confirmed = confirmLarge(preflight);
            token.ThrowIfCancellationRequested();
            if (!confirmed) return false;
        }
        token.ThrowIfCancellationRequested();
        using var pins = new PinnedAssets();
        var check = await Task.Run(() => pins.OpenAsync(copy, folder, limits, minimap == null, token), token);
        token.ThrowIfCancellationRequested();
        // Only the review touches the live project after capture. Source IDs are
        // append-only and the digest comes from the handle retained by this job.
        var credits = AttributionManifest.Review(project, check, ask);
        token.ThrowIfCancellationRequested();
        if (credits == null) return false;
        foreach (var name in pins.Files.Keys.ToArray())
        {
            if (credits.Layers.Any(item => item.Layer.LayerName == name)) continue;
            pins.Files[name].Stream.Dispose();
            pins.Files.Remove(name);
        }

        return await Task.Run(async () =>
        {
            using var fonts = new Direct2DFrameRenderer.FontSession();
            var snapshot = await PrepareAsync(copy, folder, limits, preflight, minimap, credits, pins, fonts, progress, token);
            try
            {
                token.ThrowIfCancellationRequested();
                snapshot.OpaqueWhite = still?.OpaqueWhite == true;
                progress.BeginRendering();
                await consume(snapshot, token).ConfigureAwait(false);
                // A late cancellation cannot undo a committed set.
                if (snapshot._publication is { } result) return result.Committed;
                token.ThrowIfCancellationRequested();
                return true;
            }
            finally { Interlocked.Exchange(ref snapshot._evaluate, null); }
        }, token).ConfigureAwait(false);
    }

    private static async Task<ExportSnapshot> PrepareAsync(AdventureProject copy, string folder, ResourceLimits limits,
        OutputPreflight preflight, Minimap? minimap, AttributionManifest credits, PinnedAssets pins, IFrameRenderer renderer, ExportProgress progress, CancellationToken token)
    {
        bool Included(string name) => pins.Files.ContainsKey(name);
        var assets = credits.Layers.Select(item =>
        {
            var asset = pins.Files[item.Layer.LayerName].Asset;
            return new ExportAssetIdentity(asset.Id, asset.Kind, asset.SourceId, asset.Sha256);
        }).ToImmutableArray();
        var display = copy.Layers;
        if (copy.BaseMap != null && !Included(Terrain))
            display = display with { Terrain = new(false, display.Terrain.OpacityPercent) };
        if (copy.ReferenceAssetId != null && !Included(Reference))
            display = display with { ReferenceRoute = new(false, display.ReferenceRoute.OpacityPercent) };
        if (!Included(Icon)) copy.SelectIcon(null);
        copy.SetLayers(display);

        var route = new RouteGeometry(copy);
        var bounds = route.GetBounds(token: token) ?? throw new InvalidDataException("No route to export.");
        var theme = copy.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, display, token)
            .WithCredits(SourceCredits.Capture(copy));
        if (Included(Terrain))
        {
            var raster = await new OfflineMapStore(copy, folder, limits)
                .DecodeVerifiedAsync(pins.Files[Terrain].Stream, copy.BaseMap!, token);
            map = map.WithBaseMap(raster);
        }
        if (Included(Reference))
        {
            var parts = new ReferenceRouteStore(copy, folder, limits)
                .DecodeVerified(pins.Files[Reference].Stream, bounds.Projection, token);
            map = map.WithReference(parts, token);
        }
        if (minimap != null)
        {
            var still = new MinimapSnapshot(copy, minimap, map, bounds);
            return new(copy, preflight, limits, minimap, credits, assets, renderer, progress, token, (index, cancellation) =>
                index == 0 ? still.EvaluatePreview(minimap.Name, minimap.Size, cancellation) :
                    throw new ArgumentOutOfRangeException(nameof(index)));
        }

        var icon = Included(Icon) ? new IconStore(copy, folder, limits).DecodeVerified(pins.Files[Icon].Stream, token) : null;
        var layout = display.Labels.Draw
            ? MapLabelLayout.Prepare(copy.Labels, theme, bounds.Projection, renderer, token) : null;
        var intro = new IntroSnapshot(copy.Output, map, bounds, layout, copy.Margins, icon, copy.Landmarks);
        return new(copy, preflight, limits, null, credits, assets, renderer, progress, token, intro.Evaluate);
    }

    private sealed class PinnedAssets : IDisposable
    {
        internal Dictionary<string, (ProjectAsset Asset, FileStream Stream)> Files { get; } = new();

        internal async Task<AssetCheck> OpenAsync(AdventureProject copy, string folder, ResourceLimits limits,
            bool intro, CancellationToken token)
        {
            using var root = new ProjectAssets(folder);
            var store = new ManagedAssetStore(copy, root, limits);
            var verified = ImmutableArray.CreateBuilder<ExportLayer>();
            await Pin(Recording, copy.RecordingAssetId);
            if (copy.Layers.Terrain.Visible) await Pin(Terrain, copy.BaseMap?.AssetId);
            if (copy.Layers.ReferenceRoute.Visible) await Pin(Reference, copy.ReferenceAssetId);
            if (intro && copy.Layers.Markers.Visible) await Pin(Icon, copy.IconAssetId);
            return new([], verified.ToImmutable());

            async Task Pin(string name, Guid? id)
            {
                if (id == null) return;
                string remedy = name switch
                {
                    Terrain => "Restore the imported file or hide the offline map.",
                    Reference => "Restore the imported file or hide the reference route.",
                    Icon => "Restore the imported file or select a built-in marker.",
                    _ => "Restore the original recording in its managed folder."
                };
                var asset = copy.Assets[id.Value];
                FileStream stream;
                try { stream = await store.OpenVerifiedAsync(asset.Id, token); }
                catch (InvalidDataException)
                {
                    throw new InvalidDataException($"{name} failed verification. Check resource limits. {remedy}");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new InvalidDataException($"{name} is unavailable. Check permissions and file locks. {remedy}");
                }
                Files.Add(name, (asset, stream));
                verified.Add(new(new(name, asset.SourceId, true), asset.Sha256));
            }
        }

        public void Dispose()
        {
            foreach (var file in Files.Values) file.Stream.Dispose();
            Files.Clear();
        }
    }
}
