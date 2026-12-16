using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public sealed record AppSettings(
    string FFmpegPath = "",
    string FFprobePath = "",
    int DecodedImageMiB = 512,
    int CacheMiB = 256)
{
    public const int MaxBudgetMiB = 65536;

    public string? Validate()
    {
        if (!IsToolPath(FFmpegPath) || !IsToolPath(FFprobePath))
            return "Use full local .exe paths or leave the tool fields blank.";
        if (DecodedImageMiB is < 1 or > MaxBudgetMiB || CacheMiB is < 1 or > MaxBudgetMiB)
            return $"Each memory budget must be between 1 and {MaxBudgetMiB} MiB.";
        return null;
    }

    private static bool IsToolPath(string? path) => path == "" ||
        (path != null && Path.IsPathFullyQualified(path)
            && path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':'
            && path.AsSpan(2).IndexOfAny("<>:\"|?*") < 0 && !Array.Exists(path.ToCharArray(), char.IsControl)
            && Path.GetFileName(path).Length > 4 && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
}

public sealed class SettingsConflictException : IOException
{
    public SettingsConflictException() : base("Settings changed since loading.") { }
}

public interface ISettingsStore
{
    AppSettings Current { get; }
    string? Warning { get; }
    bool CanSave { get; }
    Task LoadAsync(CancellationToken token = default);
    Task SaveAsync(AppSettings proposed, CancellationToken token = default);
}
