using System;
using System.Threading;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Export;

public static class PngPixels
{
    public static FontManifest RenderStraightBgra(IFrameRenderer renderer, FrameScene scene, FrameCamera camera,
        FrameSize size, FrameState state, Span<byte> destination, CancellationToken token = default, bool opaqueWhite = false)
    {
        token.ThrowIfCancellationRequested();
        var required = scene.Panel?.RequiredCredit(scene.Display);
        if (scene.Panel is { } panel)
            ValidateMinimap(scene, state, size, panel, required, token);
        var fonts = renderer.Render(scene, camera, size, state, destination, token);
        token.ThrowIfCancellationRequested();
        if (required != null) ValidateInk(fonts, scene.Panel!.Content);
        ConvertToStraightBgra(size, destination, token, opaqueWhite);
        return fonts;
    }

    private static void ValidateMinimap(FrameScene scene, FrameState state, FrameSize size, MinimapPanel panel,
        AttributionBlock? required, CancellationToken token)
    {
        if (panel.Content != panel.Layout.Content(size, panel.Margins))
            throw new AttributionException("Rebuild the minimap at the selected PNG dimensions.");
        bool found = false;
        foreach (var item in scene.Layers) Check(item);
        foreach (var item in state.Foreground) Check(item);
        if (required != null && !found)
            throw new AttributionException("Required minimap attribution is missing. Restore the visible source credits.");

        void Check(DrawItem item)
        {
            token.ThrowIfCancellationRequested();
            // Zero opacity does not release a visible source's credit requirement.
            if (scene.Display[item.Layer].Visible &&
                ((item.Layer == MapLayer.Terrain && panel.Sources.Terrain == null) ||
                 (item.Layer == MapLayer.ReferenceRoute && panel.Sources.Reference == null)))
                throw new AttributionException("Link the visible minimap layer to a source before exporting.");
            if (item is not AttributionBlock && item.Layer != MapLayer.Attribution) return;
            if (found || item is not AttributionBlock block || block != required)
                throw new AttributionException("Minimap attribution does not match the visible sources.");
            found = true;
        }
    }

    public static void ValidateInk(FontManifest fonts, PixelBounds content)
    {
        if (fonts.Labels.IsDefaultOrEmpty || fonts.Labels[^1] is not { IsAttribution: true, MayClip: false,
            InkBounds: { } ink } credit || !credit.UnsupportedCodePoints.IsEmpty ||
            !(ink.Right > ink.Left && ink.Bottom > ink.Top) || !content.Contains(ink))
            throw new AttributionException("Required attribution did not render inside the safe area.");
        for (int i = 0; i < fonts.Labels.Length - 1; i++)
        {
            var label = fonts.Labels[i];
            if (label.IsAttribution || label.InkBounds?.Intersects(ink) == true)
                throw new AttributionException("Text overlaps attribution. Adjust the label or enlarge the output.");
        }
    }

    // Consume a private export buffer once. WIC accepts straight BGRA8 and writes
    // RGBA in the PNG. Never convert a shared preview surface in place.
    public static void ConvertToStraightBgra(FrameSize size, Span<byte> pixels,
        CancellationToken token = default, bool opaqueWhite = false)
    {
        if (pixels.Length != size.ByteCount)
            throw new ArgumentException("Expected one tightly packed BGRA frame.", nameof(pixels));

        int stride = size.Stride;
        for (int row = 0; row < pixels.Length; row += stride)
        {
            token.ThrowIfCancellationRequested();
            for (int i = row; i < row + stride; i += FrameSize.BytesPerPixel)
            {
                byte alpha = pixels[i + 3];
                if (alpha == byte.MaxValue)
                    continue;
                if (opaqueWhite)
                {
                    int white = byte.MaxValue - alpha;
                    for (int c = 0; c < 3; c++)
                    {
                        if (pixels[i + c] > alpha) throw new ArgumentException("Premultiplied color cannot exceed alpha.");
                        pixels[i + c] = (byte)(pixels[i + c] + white);
                    }
                    pixels[i + 3] = byte.MaxValue;
                    continue;
                }
                if (alpha == 0)
                {
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
                    continue;
                }

                pixels[i] = Straight(pixels[i], alpha);
                pixels[i + 1] = Straight(pixels[i + 1], alpha);
                pixels[i + 2] = Straight(pixels[i + 2], alpha);
            }
        }
    }

    private static byte Straight(byte channel, byte alpha)
    {
        if (channel > alpha)
            throw new ArgumentException("Premultiplied color cannot exceed alpha.");

        // Round to nearest, with ties up. Integer division alone darkens low-alpha edges.
        return (byte)((channel * byte.MaxValue + alpha / 2) / alpha);
    }
}
