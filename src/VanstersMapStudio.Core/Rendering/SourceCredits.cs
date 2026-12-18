using System;
using System.Collections.Generic;

namespace VanstersMapStudio.Core.Rendering;

// Capture the source text before handing a composition to a rendering worker.
// The personal GPX importer generates a provenance note, not a required credit.
public sealed record SourceCredits(string? Terrain, string? Reference, string? Icon)
{
    public static SourceCredits Capture(AdventureProject project) =>
        new(Credit(project, project.BaseMap?.AssetId), Credit(project, project.ReferenceAssetId),
            Credit(project, project.IconAssetId));

    private static string? Credit(AdventureProject project, Guid? id)
    {
        if (id == null) return null;
        var asset = project.Assets[id.Value];
        return project.Sources.Find(asset.SourceId)?.Attribution ??
            throw new AttributionException("The selected asset has no source. Restore its source record.");
    }

    public AttributionBlock? ForFrame(LayerSettings display, bool customIcon, SafeMargins margins, ThemeFont font)
    {
        var lines = new List<string>(3);
        if (display.Terrain.Visible) Add(Terrain);
        if (display.ReferenceRoute.Visible) Add(Reference);
        if (display.Markers.Visible && customIcon) Add(Icon);
        return lines.Count == 0 ? null : new(string.Join("\n", lines), margins, font);

        void Add(string? credit)
        {
            if (credit == null || string.Equals(credit.Trim(), "None", StringComparison.OrdinalIgnoreCase)) return;
            if (string.IsNullOrWhiteSpace(credit) || credit.Length > MapLabels.MaxHeadingLength || credit.Contains('\0'))
                throw new AttributionException("Check the required attribution text in the source record.");
            if (!lines.Contains(credit)) lines.Add(credit);
        }
    }
}

public sealed record AttributionBlock(string Text, SafeMargins Margins, ThemeFont Font)
    : DrawItem(MapLayer.Attribution);

public sealed class AttributionException(string message) : InvalidOperationException(message);
