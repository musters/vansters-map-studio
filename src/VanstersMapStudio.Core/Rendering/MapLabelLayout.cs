using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

// Positions are evaluated in physical output pixels. Only the place anchors
// move with the camera. The route bounds and original project grid stay intact.
public sealed class MapLabelLayout
{
    private const int MinimumHeadingInset = 20;
    private const int GuideClearance = 4;
    private const int HeadingGap = 6;
    private sealed record Entry(string Role, MapText Label, PixelPoint Offset, MapPoint? Anchor);
    private readonly ImmutableArray<Entry> _entries;
    public int HaloPixels { get; }
    private MapLabelLayout(ImmutableArray<Entry> entries, int haloPixels)
    {
        _entries = entries;
        HaloPixels = haloPixels;
    }
    public string Role(int index) => index < _entries.Length ? _entries[index].Role : "Landmark";

    public static MapLabelLayout Prepare(MapLabels labels, MapTheme theme, ProjectProjection projection,
        IFrameRenderer renderer, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        labels.Validate(projection);
        var entries = ImmutableArray.CreateBuilder<Entry>();
        double top = 0;
        if (labels.ShowTitle) Add("Title", labels.Title, theme.TitleFont, null);
        if (labels.ShowRegion) Add("Region", labels.Region, theme.LabelFont, null);
        for (int i = 0; i < labels.Places.Length; i++)
        {
            var place = labels.Places[i];
            Add($"Place {i + 1}", place.Text, theme.LabelFont, projection.Project(place.Location));
        }
        return new MapLabelLayout(entries.ToImmutable(), labels.HaloPixels);

        void Add(string role, string text, ThemeFont font, MapPoint? anchor)
        {
            token.ThrowIfCancellationRequested();
            var metrics = renderer.Measure(text, font, token);
            PixelPoint offset = anchor == null
                ? new(0, top)
                : new(-metrics.WidthPixels / 2, -metrics.HeightPixels / 2);
            var item = new MapText(default, text, font, theme.Text) { HaloPixels = labels.HaloPixels };
            entries.Add(new(role, item, offset, anchor));
            if (anchor == null)
                top += metrics.HeightPixels + HeadingGap + 2 * labels.HaloPixels;
        }
    }

    public ImmutableArray<DrawItem> At(FrameCamera camera, FrameSize size, CancellationToken token = default) =>
        At(camera, size, SafeMargins.Default, token);

    public ImmutableArray<DrawItem> At(FrameCamera camera, FrameSize size, SafeMargins margins,
        CancellationToken token = default, Rgba? textColor = null)
    {
        token.ThrowIfCancellationRequested();
        var transform = new FrameTransform(camera, size);
        var title = margins.Title(size);
        var items = ImmutableArray.CreateBuilder<DrawItem>(_entries.Length);
        foreach (var entry in _entries)
        {
            token.ThrowIfCancellationRequested();
            var clearance = entry.Label.HaloPixels + GuideClearance;
            var origin = entry.Anchor is MapPoint anchor ? transform.WorldToScreen(anchor) :
                new PixelPoint(Math.Max(MinimumHeadingInset, title.Left + clearance),
                    Math.Max(MinimumHeadingInset, title.Top + clearance));
            var pixel = new PixelPoint(origin.X + entry.Offset.X, origin.Y + entry.Offset.Y);
            items.Add(entry.Label with { TopLeft = transform.ScreenToWorld(pixel), Color = textColor ?? entry.Label.Color });
        }
        return items.MoveToImmutable();
    }
}
