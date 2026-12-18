using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Export;

// Keep the render selection and its notices together. Only the explicit public
// fields below belong in the sidecars, never project data or layer display names.
public sealed class AttributionManifest
{
    private sealed record Credit(Guid SourceId, string Provider, string DatasetVersion, string Attribution,
        string Licence, string PermittedUse, string? PublicUrl, DateOnly AcquiredOn);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly ImmutableArray<Credit> _credits;
    public ImmutableArray<ExportLayer> Layers { get; }

    private AttributionManifest(ImmutableArray<ExportLayer> layers, ImmutableArray<Credit> credits)
    {
        Layers = layers;
        _credits = credits;
    }

    public static AttributionManifest? Review(AdventureProject project, AssetCheck selection,
        Func<LicenceReview, ReviewDecision> ask)
    {
        var layers = project.CommercialUse.ReviewVisible(project.Sources, selection.GetVerifiedLayers(), ask);
        if (layers == null) return null;

        var seen = new HashSet<Guid>();
        var credits = ImmutableArray.CreateBuilder<Credit>();
        foreach (var item in layers.Value)
        {
            if (!ContentHash.IsValid(item.ContentSha256))
                throw new InvalidDataException("Verify the selected source before generating credits.");
            if (!seen.Add(item.Layer.SourceId)) continue;
            var source = project.Sources.Find(item.Layer.SourceId)
                ?? throw new InvalidDataException("A reviewed source is missing.");
            credits.Add(new(source.Id, source.Provider, source.DatasetVersion, source.Attribution,
                source.Licence, source.PermittedUse, source.PublicUrl, source.AcquiredOn));
        }
        return new(layers.Value, credits.ToImmutable());
    }

    // The coordinator owns a private staging location and publishes the complete
    // set only after validation. Never open the media file or replace a sidecar.
    public async Task<(string Text, string Json)> StageAsync(string stagedOutputPath, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(stagedOutputPath);
        string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stagedOutputPath));
        if (Path.GetFileName(output).Length == 0)
            throw new ArgumentException("Specify a staged file or sequence name.", nameof(stagedOutputPath));
        string textPath = output + ".credits.txt";
        string jsonPath = output + ".credits.json";
        bool createdText = false, createdJson = false;
        try
        {
            await using var text = Create(textPath);
            createdText = true;
            await using var json = Create(jsonPath);
            createdJson = true;
            await WriteTextAsync(text, token).ConfigureAwait(false);
            await JsonSerializer.SerializeAsync(json, new { Sources = _credits }, JsonOptions, token).ConfigureAwait(false);
            await json.FlushAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return (textPath, jsonPath);
        }
        catch
        {
            try { if (createdJson) File.Delete(jsonPath); }
            finally { if (createdText) File.Delete(textPath); }
            throw;
        }

        static FileStream Create(string path) =>
            new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, useAsync: true, bufferSize: 4096);
    }

    private async Task WriteTextAsync(Stream stream, CancellationToken token)
    {
        await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true) { NewLine = "\n" };
        await Line("Source credits");
        if (_credits.IsEmpty) await Line("No source layers used.");
        foreach (var source in _credits)
        {
            token.ThrowIfCancellationRequested();
            await Line("");
            await Line($"Provider: {source.Provider}");
            await Line($"Dataset version: {source.DatasetVersion}");
            await Line($"Attribution: {source.Attribution}");
            await Line($"Licence: {source.Licence}");
            await Line($"Permitted use: {source.PermittedUse}");
            if (source.PublicUrl != null) await Line($"Public URL: {source.PublicUrl}");
            await Line($"Acquired: {source.AcquiredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }
        await writer.FlushAsync(token).ConfigureAwait(false);

        Task Line(string value) => writer.WriteLineAsync(value.AsMemory(), token);
    }
}
