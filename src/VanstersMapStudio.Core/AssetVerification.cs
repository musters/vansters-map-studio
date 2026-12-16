using System;
using System.Collections.Immutable;
using System.IO;

namespace VanstersMapStudio.Core;

// A composition supplies the names and visibility for this particular use.
// Explicitly hiding an optional layer does not change the managed asset.
public sealed record AssetLayer(Guid AssetId, string LayerName, bool IsOptional = false, bool IsVisible = true);

public enum AssetProblem { Missing, Changed, Unreadable, SizeLimit }

public sealed record AssetIssue(ProjectAsset Asset, string LayerName, AssetProblem Problem)
{
    public string Guidance => Problem switch
    {
        AssetProblem.Missing => "Missing file. Restore the original at the path shown.",
        AssetProblem.Changed => "Content changed. Restore the version originally imported.",
        AssetProblem.SizeLimit => "File exceeds the configured limit. Review the file size and Settings.",
        _ => "Cannot read the file. Check permissions, file locks and links."
    };
}

public sealed class AssetCheck(ImmutableArray<AssetIssue> issues, ImmutableArray<ExportLayer> verified)
{
    public ImmutableArray<AssetIssue> Issues { get; } = issues;
    public bool CanProceed => Issues.IsEmpty;

    // Never return a silently reduced selection when a visible layer failed.
    public ImmutableArray<ExportLayer> GetVerifiedLayers()
    {
        if (!CanProceed)
            throw new InvalidDataException($"Layer “{Issues[0].LayerName}” is unavailable. {Issues[0].Guidance}");
        return verified;
    }
}
