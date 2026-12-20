using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Export;

public sealed record OverwriteRequest(string Folder, IReadOnlyList<string> Names, bool IncludesSequence);
public sealed record Publication(bool Committed, string? RetainedFolder = null);

public sealed class OutputRecoveryException(string folder, Exception cause)
    : IOException("Could not restore all previous output. Keep the recovery folder and inspect its previous directory.", cause)
{
    public string RecoveryFolder { get; } = folder;
}

public sealed class AtomicOutput
{
    private const int CreditFileCount = 2;
    public const string ManifestSuffix = ".manifest.json";
    private readonly Action<int>? _beforeInstall;

    public AtomicOutput() { }
    internal AtomicOutput(Action<int> beforeInstall) => _beforeInstall = beforeInstall;

    private sealed class Part(string target, string stage, string backup, bool directory)
    {
        internal string Target => target;
        internal string Stage => stage;
        internal string Backup => backup;
        internal bool Directory => directory;
        internal string? Original, Validated;
        internal bool Installed;
    }

    // Run on the export worker. The writer stages media and its manifest after
    // credit creation. Validators must throw on rejection and close their handles.
    public async Task<Publication> PublishAsync(string destination, OutputKind kind, AttributionManifest credits,
        Func<string, CancellationToken, Task> write, Func<string, CancellationToken, Task> validate,
        Func<OverwriteRequest, CancellationToken, Task<bool>> confirm, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(credits);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentNullException.ThrowIfNull(confirm);
        bool sequence = kind == OutputKind.PngSequence;
        string target = CheckDestination(destination, kind);
        string parent = Path.GetDirectoryName(target)!;
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant())));
        using var reservation = new EventWaitHandle(false, EventResetMode.ManualReset,
            $@"Global\VanstersMapStudio.Export.{key}", out bool owned);
        if (!owned) throw new IOException("Another export is using this destination.");

        string root = Path.Combine(parent, $".vms-{Guid.NewGuid():N}.pending");
        string staged = Path.Combine(root, "new", Path.GetFileName(target));
        string previous = Path.Combine(root, "previous", Path.GetFileName(target));
        Part[] parts = [new(target + ".credits.txt", staged + ".credits.txt", previous + ".credits.txt", false),
            new(target + ".credits.json", staged + ".credits.json", previous + ".credits.json", false),
            new(target + ManifestSuffix, staged + ManifestSuffix, previous + ManifestSuffix, false),
            new(target, staged, previous, sequence)];
        bool committed = false, retain = false;
        if (Path.Exists(root)) throw new IOException("Cannot reserve export staging.");
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            Directory.CreateDirectory(Path.GetDirectoryName(previous)!);
            if (sequence) Directory.CreateDirectory(staged);
            await credits.StageAsync(staged, token).ConfigureAwait(false);
            foreach (var part in parts.Take(CreditFileCount))
                part.Validated = await Fingerprint(part.Stage, false, true, token).ConfigureAwait(false);
            await write(staged, token).ConfigureAwait(false);
            foreach (var part in parts.Skip(CreditFileCount))
                part.Validated = await Fingerprint(part.Stage, part.Directory, true, token).ConfigureAwait(false);
            await validate(staged, token).ConfigureAwait(false);

            foreach (var part in parts)
                part.Original = await Fingerprint(part.Target, part.Directory, false, token).ConfigureAwait(false);
            var existing = parts.Where(p => p.Original != null).Select(p => Path.GetFileName(p.Target)).ToArray();
            bool approved = existing.Length == 0 ||
                await confirm(new(parent, existing, sequence && parts[^1].Original != null), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (approved)
            {
                foreach (var part in parts)
                {
                    if (await Fingerprint(part.Stage, part.Directory, true, token).ConfigureAwait(false) != part.Validated ||
                        await Fingerprint(part.Target, part.Directory, false, token).ConfigureAwait(false) != part.Original)
                        throw new IOException("The output changed during review. Check the destination and try again.");
                }
                if (Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(staged)!).Count() != parts.Length)
                    throw new InvalidDataException("Unexpected staged files. Check the output and its sidecars.");
                token.ThrowIfCancellationRequested();
                try
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        var part = parts[i];
                        Install(part, i);
                        // A different writer can still win the race between review and rename.
                        // Verify the exact item displaced before discarding any backup.
                        if (part.Original != null &&
                            await Fingerprint(part.Backup, part.Directory, false, CancellationToken.None)
                                .ConfigureAwait(false) != part.Original)
                            throw new IOException("Existing output changed during replacement.");
                    }
                    committed = true;
                }
                catch (Exception failure)
                {
                    var errors = new List<Exception>();
                    foreach (var part in parts.Reverse())
                    {
                        try { await UndoAsync(part).ConfigureAwait(false); }
                        catch (Exception error) { errors.Add(error); }
                    }
                    if (errors.Count != 0)
                    {
                        retain = true;
                        errors.Add(failure);
                        throw new OutputRecoveryException(root, new AggregateException(errors));
                    }
                    throw;
                }
            }
        }
        finally
        {
            if (!retain)
            {
                try { Directory.Delete(root, recursive: true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    if (!committed) throw new OutputRecoveryException(root, error);
                    retain = true;
                }
            }
        }
        return new(committed, retain ? root : null);
    }

    private void Install(Part part, int index)
    {
        if (part.Directory && part.Original != null) Directory.Move(part.Target, part.Backup);
        _beforeInstall?.Invoke(index);
        if (part.Directory) Directory.Move(part.Stage, part.Target);
        else if (part.Original != null) File.Replace(part.Stage, part.Target, part.Backup);
        else File.Move(part.Stage, part.Target);
        part.Installed = true;
    }

    private static async Task UndoAsync(Part part)
    {
        if (part.Installed)
        {
            if (await Fingerprint(part.Target, part.Directory, true, CancellationToken.None).ConfigureAwait(false)
                != part.Validated)
                throw new IOException("Published content changed before rollback.");
            if (part.Directory) Directory.Move(part.Target, part.Stage);
            else File.Move(part.Target, part.Stage);
        }
        if (part.Original == null) return;
        if (part.Directory && Directory.Exists(part.Backup)) Directory.Move(part.Backup, part.Target);
        else if (!part.Directory && File.Exists(part.Backup)) File.Move(part.Backup, part.Target);
        else if (part.Installed || !Path.Exists(part.Target)) throw new IOException("Missing previous output.");
    }

    private static string CheckDestination(string path, OutputKind kind)
    {
        if (!Enum.IsDefined(kind) || !Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) ||
            path.AsSpan(2).Contains(':') || path.EndsWith(' ') || path.EndsWith('.'))
            throw new ArgumentException("Choose a full local export path.");
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string? parent = Path.GetDirectoryName(target);
        string name = Path.GetFileName(target);
        if (name.Length == 0 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.EndsWith(".vmsproj", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a valid output name.");
        if (parent == null || !Directory.Exists(parent) || new DriveInfo(target[..1]).DriveType == DriveType.Network ||
            target.Split(Path.DirectorySeparatorChar).Contains("Assets", StringComparer.OrdinalIgnoreCase))
            throw new IOException("Choose a local output folder outside managed Assets.");
        for (var folder = new DirectoryInfo(parent); folder != null; folder = folder.Parent)
            RejectLink(folder.Attributes);
        if (kind != OutputKind.PngSequence &&
            !target.EndsWith(kind == OutputKind.Video ? ".mp4" : ".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose the matching output extension.");
        return target;
    }

    private static void RejectLink(FileAttributes attributes)
    {
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Use ordinary export files and folders without links.");
    }

    // Stream file contents in bounded chunks. Reject a changed enumeration order conservatively.
    private static async Task<string?> Fingerprint(string path, bool directory, bool required, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) when (!required) { return null; }
        RejectLink(attributes);
        if (directory != attributes.HasFlag(FileAttributes.Directory))
            throw new IOException("A file or folder of the wrong type occupies the output path.");

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (directory)
        {
            bool any = false;
            foreach (string frame in Directory.EnumerateFileSystemEntries(path))
            {
                token.ThrowIfCancellationRequested();
                RejectLink(File.GetAttributes(frame));
                if (!frame.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileNameWithoutExtension(frame) is not [.., >= '0' and <= '9'] || Directory.Exists(frame))
                    throw new IOException("Choose a dedicated sequence folder containing only numbered PNG files.");
                await Add(frame).ConfigureAwait(false);
                any = true;
            }
            if (!any && required) throw new InvalidDataException("No sequence frames were written.");
        }
        else await Add(path).ConfigureAwait(false);
        return Convert.ToHexString(digest.GetHashAndReset());

        async Task Add(string file)
        {
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (required && input.Length == 0) throw new InvalidDataException("Empty staged output.");
            digest.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFileName(file))));
            digest.AppendData(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        }
    }
}
