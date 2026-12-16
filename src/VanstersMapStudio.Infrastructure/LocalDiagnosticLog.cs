using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Infrastructure;

public sealed class LocalDiagnosticLog : IDiagnosticLog
{
    private const int DefaultFileBytes = 1024 * 1024;
    private const int ArchiveCount = 4;
    private const int LockRetries = 10;
    private const int LockRetryMilliseconds = 20;
    private const string ActiveFile = "studio.jsonl";
    private readonly string _directory;
    private readonly int _maxFileBytes;
    private readonly object _gate = new();

    public LocalDiagnosticLog(string directory, int maxFileBytes = DefaultFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileBytes);
        _directory = Path.GetFullPath(directory);
        _maxFileBytes = maxFileBytes;
    }

    public Task<DiagnosticResult> WriteAsync(DiagnosticEvent kind, CancellationToken cancellationToken = default)
    {
        var (code, severity, guidance) = kind switch
        {
            DiagnosticEvent.ApplicationStarted => ("START", "Information", ""),
            DiagnosticEvent.ApplicationStopped => ("STOP", "Information", ""),
            DiagnosticEvent.ImportFailed => ("IMPORT", "Error", "Check the source file format and read access, then retry."),
            DiagnosticEvent.ExportFailed => ("EXPORT", "Error", "Check destination permissions, free space and export settings, then retry."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        var id = $"VMS-{code}-{Guid.NewGuid():N}";
        var timestampUtc = DateTimeOffset.UtcNow;
        return Task.Run(() =>
        {
            var data = JsonSerializer.SerializeToUtf8Bytes(new { timestampUtc, severity, eventName = kind.ToString(), id, guidance });
            try
            {
                lock (_gate)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Append(data, cancellationToken);
                }
                return new DiagnosticResult(id, guidance, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A full disk or inaccessible log folder must not mask the original failure.
                return new DiagnosticResult(id, guidance, false);
            }
        }, cancellationToken);
    }

    private FileStream AcquireLease(CancellationToken cancellationToken)
    {
        var path = Path.Combine(_directory, "studio.lock");
        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (attempt < LockRetries)
            {
                // A second instance may be rotating the same files. Only retry before writing.
                Thread.Sleep(LockRetryMilliseconds);
            }
        }
    }

    private void Append(byte[] data, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        using var lease = AcquireLease(cancellationToken);
        var active = new FileInfo(Path.Combine(_directory, ActiveFile));
        if (active.Exists && active.Length > 0 && active.Length + data.Length + 1 > _maxFileBytes)
        {
            for (int index = ArchiveCount; index >= 1; index--)
            {
                string previous = index == 1 ? active.FullName : ArchivePath(index - 1);
                if (File.Exists(previous))
                    File.Move(previous, ArchivePath(index), overwrite: true);
            }
        }

        using var stream = new FileStream(active.FullName, FileMode.Append, FileAccess.Write, FileShare.Read);
        stream.Write(data);
        stream.WriteByte((byte)'\n');
    }

    private string ArchivePath(int index) => Path.Combine(_directory, $"studio.{index}.jsonl");
}
