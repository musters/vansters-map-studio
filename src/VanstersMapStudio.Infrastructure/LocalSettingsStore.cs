using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Infrastructure;

public sealed class LocalSettingsStore : ISettingsStore
{
    private const int SchemaVersion = 2;
    private const int OriginalVersion = 1;
    private const int MaxSettingsBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true
    };

    private sealed record Document(int Version, AppSettings Settings);

    private readonly string _path;
    private readonly Func<long> _memoryCapacity;
    private byte[]? _loadedBytes;
    private readonly SemaphoreSlim _gate = new(1, 1);
    public AppSettings Current { get; private set; } = new();
    public string? Warning { get; private set; }
    public bool CanSave { get; private set; }

    public LocalSettingsStore(string directory, Func<long>? memoryCapacity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _memoryCapacity = memoryCapacity ?? (() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        _path = Path.Combine(Path.GetFullPath(directory), "settings.json");
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Current = await Task.Run(() => Read(token), token).ConfigureAwait(false);
            Warning = null;
            CanSave = true;
        }
        catch (ResourceCapacityException ex)
        {
            Current = new();
            Warning = ex.Message + " Defaults are active. Saving will back up the original file.";
            CanSave = true;
        }
        catch (JsonException)
        {
            Current = new();
            Warning = "Invalid settings. Defaults are active. Saving will back up the invalid file.";
            CanSave = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Current = new();
            Warning = "Settings are unreadable or incompatible. Using defaults. Check settings.json and restart before saving.";
            CanSave = false;
        }
        finally { _gate.Release(); }
    }

    private byte[]? ReadBytes()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            if (stream.Length > MaxSettingsBytes)
                throw new IOException("Settings file is too large.");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private AppSettings Read(CancellationToken token)
    {
        _loadedBytes = ReadBytes();
        if (_loadedBytes == null)
            return new();

        token.ThrowIfCancellationRequested();
        using var json = JsonDocument.Parse(_loadedBytes);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
            throw new JsonException();
        if (number is not (OriginalVersion or SchemaVersion))
            throw new NotSupportedException();
        var document = root.Deserialize<Document>(Options);
        if (document?.Settings == null || document.Settings.Validate() != null)
            throw new JsonException();
        CheckCapacity(document.Settings, new AppSettings());
        return document.Settings;
    }

    private void CheckCapacity(AppSettings proposed, AppSettings previous)
    {
        if (proposed.RaisesLimitsFrom(previous) &&
            new ResourceLimits(proposed).CapacityWarning(_memoryCapacity()) is string warning)
            throw new ResourceCapacityException(warning);
    }

    public async Task SaveAsync(AppSettings proposed, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        if (proposed.Validate() is string error)
            throw new ArgumentException(error, nameof(proposed));

        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!CanSave)
                throw new InvalidOperationException("Load compatible settings before saving.");
            CheckCapacity(proposed, Current);
            await Task.Run(() => Persist(proposed, token), token).ConfigureAwait(false);
            Current = proposed;
            Warning = null;
        }
        finally { _gate.Release(); }
    }

    private void Persist(AppSettings proposed, CancellationToken token)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new Document(SchemaVersion, proposed), Options);
        if (data.Length > MaxSettingsBytes)
            throw new IOException("Settings exceed the file size limit.");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            // Serialize the comparison and replacement across running instances.
            using var lease = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var previous = ReadBytes();
            if ((previous == null) != (_loadedBytes == null) || !previous.AsSpan().SequenceEqual(_loadedBytes))
                throw new SettingsConflictException();

            token.ThrowIfCancellationRequested();
            if (Warning != null)
                File.Replace(temporary, _path, $"{_path}.{Guid.NewGuid():N}.bak");
            else
                File.Move(temporary, _path, overwrite: previous != null);
            _loadedBytes = data;
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
