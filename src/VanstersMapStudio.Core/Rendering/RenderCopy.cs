using System;
using System.IO;

namespace VanstersMapStudio.Core;

public sealed partial class AdventureProject
{
    // Called synchronously on the owning project thread. The job can change its
    // reviewed visibility without changing the editor, subscriptions or history.
    public AdventureProject CopyForRendering()
    {
        if (RecordingAssetId.HasValue && Recording == null)
            throw new InvalidDataException("Restore the recorded GPX and reopen the project before exporting.");
        var copy = new AdventureProject(Name, Activity, Title, Region, Date, Grid, ProjectId)
        {
            RouteSegments = RouteSegments, RecordingAssetId = RecordingAssetId, Recording = Recording,
            Processing = Processing, Output = Output, Theme = new(Theme.Defaults, Theme.Overrides),
            Layers = Layers, Margins = Margins, Labels = Labels, Landmarks = Landmarks, Minimaps = Minimaps,
            BaseMap = BaseMap, ReferenceAssetId = ReferenceAssetId, ReferencePermission = ReferencePermission,
            IconAssetId = IconAssetId
        };
        foreach (var id in new[] { RecordingAssetId, BaseMap?.AssetId, ReferenceAssetId, IconAssetId })
        {
            if (id is not Guid key || copy.Assets.ContainsKey(key)) continue;
            var asset = Assets[key];
            if (copy.Sources.Find(asset.SourceId) == null)
                copy.Sources.Register(Sources.Find(asset.SourceId) ??
                    throw new InvalidDataException("A selected asset has no registered source."));
            copy.RegisterAsset(asset);
        }
        return copy;
    }
}
