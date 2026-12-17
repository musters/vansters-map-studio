using System.Collections.Immutable;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Tests.Fixtures;

internal static class RenderingScene
{
    internal static readonly MapPoint Center = new(765975.641, 3805993.134);
    internal static MapPoint At(double x, double y) => new(Center.Easting + x, Center.Northing + y);

    internal static (FrameScene Scene, FrameCamera Camera, FrameState State) Create(int scale)
    {
        // Independent 4 x 2 raster: charcoal land in the west and blue water in the east.
        var raster = new MapRaster(At(-640, 360), At(640, -360), new FrameSize(4, 2),
        [
            37,38,32,255, 37,38,32,255, 85,75,48,255, 85,75,48,255,
            37,38,32,255, 37,38,32,255, 85,75,48,255, 85,75,48,255
        ]);
        ImmutableArray<MapPoint> points =
        [
            At(-360,-180), At(-240,-180), At(-160,-60), At(-65,-90),
            At(50,40), At(180,40), At(260,150), At(360,115)
        ];
        var theme = ProjectTheme.CreateDefault().Current;
        var route = new RouteStroke(points, theme.Route, theme.RouteWidthPixels * scale);
        var progress = new RouteStroke(points[..4], theme.Progress, theme.ProgressWidthPixels * scale);
        var label = new MapText(At(-380, 300), "North Ridge  12.5 km",
            theme.LabelFont with { SizePixels = theme.LabelFont.SizePixels * scale }, theme.Text);
        return (new FrameScene(default, [raster, route]), new FrameCamera(Center, 1d / scale),
            new FrameState(225, [progress, label]));
    }
}
