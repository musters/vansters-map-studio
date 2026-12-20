using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;

namespace VanstersMapStudio;

// Keep the technical record separate from project serialization and free-form notices.
internal sealed class ExportManifest(Utf8JsonWriter json, int firstIndex, int count)
{
    private const int SchemaVersion = 1;
    private sealed record CreditFile(string Name, string Sha256);
    private byte[]? _previous;
    private int _rendered;
    private string? _encoderVersion;

    internal async Task BeginAsync(ExportSnapshot job, string path, JsonElement composition, CancellationToken token)
    {
        string name = Path.GetFileName(path);
        var timing = job.Output.Timing;
        var kind = job.Preflight.Kind;
        var text = await CreditAsync(path + ".credits.txt", token).ConfigureAwait(false);
        var data = await CreditAsync(path + ".credits.json", token).ConfigureAwait(false);
        json.WriteStartObject();
        json.WriteNumber("SchemaVersion", SchemaVersion);
        json.WriteString("AppVersion", Version(typeof(ExportSnapshot)));
        json.WriteString("Renderer", nameof(Direct2DFrameRenderer));
        json.WriteString("RendererVersion", Version(typeof(Direct2DFrameRenderer)));
        json.WritePropertyName("Output");
        JsonSerializer.Serialize(json, new
        {
            Name = name, Kind = kind.ToString(), job.Size.Width, job.Size.Height, FrameCount = count,
            FirstFrameIndex = firstIndex,
            Color = kind == OutputKind.Video ? "BT.709 limited yuv420p" : "sRGB straight RGBA8"
        });
        if (kind is OutputKind.MinimapPng or OutputKind.IntroPng)
            json.WriteBoolean("OpaqueWhite", job.OpaqueWhite);
        if (kind == OutputKind.PngSequence)
            json.WriteString("FirstFile", PngOutputValidator.FrameName(0, count));
        if (kind != OutputKind.MinimapPng)
        {
            json.WritePropertyName("Intro");
            JsonSerializer.Serialize(json, new
            {
                timing.Seconds, timing.ActualSeconds, timing.FrameCount, timing.RateNumerator,
                timing.RateDenominator, job.Output.Schedule!.Starts, job.Output.Easing
            });
        }
        json.WritePropertyName("Composition");
        composition.WriteTo(json);
        json.WritePropertyName("Sources");
        JsonSerializer.Serialize(json, job.Assets.Select(asset => new
        {
            AssetId = asset.Id, asset.Kind, asset.SourceId, asset.Sha256
        }));
        json.WritePropertyName("Credits");
        JsonSerializer.Serialize(json, new
        {
            Text = text, Json = data,
            SourceIds = job.Credits.Layers.Select(item => item.Layer.SourceId).Distinct()
        });
        json.WriteStartArray("FontChanges");
        json.Flush();
    }

    internal static JsonElement Capture(AdventureProject copy, Minimap? minimap, Guid? savedId)
    {
        var theme = copy.Theme.Current;
        return JsonSerializer.SerializeToElement(new
        {
            // Keep route samples and minimap anchors private as project settings evolve.
            copy.ProjectId, Processing = new { copy.Processing.CollapseRepeatedPositions },
            copy.Margins, copy.Layers, copy.Labels.HaloPixels,
            Minimap = minimap == null ? null : new
            {
                Id = savedId, minimap.LandmarkId,
                Camera = new { minimap.Camera.Local, minimap.Camera.Zoom, minimap.Camera.XPercent, minimap.Camera.YPercent },
                Layout = new { minimap.Layout.OpacityPercent, minimap.Layout.CornerRadius, minimap.Layout.Padding, minimap.Layout.Labels }
            },
            Theme = new
            {
                theme.SchemaVersion, theme.Background, theme.Water, theme.Contours, theme.Route,
                theme.Progress, theme.Landmark, theme.Activity, theme.Text, theme.TitleFont, theme.LabelFont,
                theme.RouteWidthPixels, theme.RouteCap, theme.RouteJoin, theme.ProgressWidthPixels,
                theme.OrientMarker, theme.Icon, theme.ActivitySizePixels, theme.StarSizePixels
            }
        });
    }

    internal async Task CheckEncoderAsync(IVideoEncoder encoder, CancellationToken token)
    {
        if (encoder is not FFmpegEncoder ffmpeg)
            throw new InvalidDataException("A verified FFmpeg encoder is required for publication.");
        _encoderVersion = await ffmpeg.GetVersionAsync(token).ConfigureAwait(false);
    }

    internal void Record(int index, FontManifest fonts)
    {
        if (_rendered >= count || index != firstIndex + _rendered)
            throw new InvalidDataException("Render each output frame once in order for the export manifest.");
        _rendered++;
        byte[] report = JsonSerializer.SerializeToUtf8Bytes(fonts);
        if (report.AsSpan().SequenceEqual(_previous)) return;
        json.WriteStartObject();
        json.WriteNumber("FrameIndex", index);
        json.WritePropertyName("Fonts");
        json.WriteRawValue(report, skipInputValidation: true);
        json.WriteEndObject();
        json.Flush();
        _previous = report;
    }

    internal void Finish(ExportSnapshot job)
    {
        if (_rendered != count) throw new InvalidDataException("Missing rendered frames for the export manifest.");
        json.WriteEndArray();
        if (job.Preflight.Kind == OutputKind.Video)
        {
            if (_encoderVersion == null) throw new InvalidDataException("Missing video encoder version.");
            json.WritePropertyName("Encoder");
            JsonSerializer.Serialize(json, new
            {
                Name = "FFmpeg", Version = _encoderVersion, Codec = "libx264", job.Output.Preset.Control
            });
        }
        json.WriteEndObject();
        json.Flush();
    }

    private static string Version(Type type) =>
        type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? type.Assembly.GetName().Version?.ToString() ?? throw new InvalidDataException("Missing component version.");

    private static async Task<CreditFile> CreditAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        byte[] digest = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
        return new(Path.GetFileName(path), Convert.ToHexString(digest));
    }
}
