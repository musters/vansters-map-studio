using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Rendering;

internal static unsafe partial class WindowsGraphics
{
    private const int MaxLabelLength = MapLabels.MaxHeadingLength;
    private static readonly Guid TextLayout2 = new("1093C18F-8D5E-43F0-B064-0917311B525E");

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct TextRange(uint Start, uint Length);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct TextMetrics(float Left, float Top, float Width, float WidthIncludingTrailingWhitespace,
        float Height, float LayoutWidth, float LayoutHeight, uint MaxBidiReorderingDepth, uint LineCount);

    internal static TextMeasurement Text(nint factory, string text, ThemeFont font, CancellationToken token,
        nint target = 0, Point origin = default, Rgba color = default, int halo = 0, FrameSize frame = default,
        PixelBounds? creditArea = null, PixelBounds? panelArea = null, float? placementGap = null, nint pinnedFonts = 0)
    {
        const int clearance = 6;
        const string fitError = "Attribution does not fit. Enlarge the view or output, or reduce the title-safe margin.";
        ArgumentException.ThrowIfNullOrEmpty(text);
        float? wrapWidth = null;
        if (creditArea is { } safe)
        {
            wrapWidth = (float)(safe.Right - safe.Left - 2 * clearance);
            if (wrapWidth <= 0) throw new AttributionException(fitError);
            if (text.Length > MaxLabelLength)
                throw new AttributionException($"Combined attribution exceeds {MaxLabelLength} UTF-16 units. Review the visible sources.");
        }
        const string labelFitError = "The visit label does not fit. Reduce label density or padding, or enlarge the minimap.";
        float labelInset = halo + clearance;
        if (panelArea is { } panel && placementGap is float gap)
        {
            // Keep the shaped text on one side of the symbol. DirectWrite wraps
            // within the larger available width, including fallback glyphs.
            double left = origin.X - 2 * gap - panel.Left;
            double right = panel.Right - origin.X;
            wrapWidth = (float)Math.Min(panel.Right - panel.Left, Math.Max(left, right)) - 2 * labelInset;
            if (wrapWidth <= 0) throw new ArgumentException(labelFitError);
        }
        if (halo is < 0 or > MapLabels.MaxHalo) throw new ArgumentOutOfRangeException(nameof(halo));
        ArgumentNullException.ThrowIfNull(font);
        font.Validate();
        if (text.Length > MaxLabelLength || text.Contains('\0'))
            throw new ArgumentException($"Use at most {MaxLabelLength} UTF-16 units and no null characters.");

        using var local = pinnedFonts == 0 ? SystemFonts(factory) : null;
        nint collection = local?.Handle ?? pinnedFonts;
        var families = font.SearchOrder.ToArray();
        var faces = new Owned?[families.Length];
        try
        {
            for (int i = 0; i < families.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                faces[i] = Match(collection, families[i]);
            }
            int primary = Array.FindIndex(faces, face => face != null);
            if (primary < 0 && creditArea.HasValue)
                throw new AttributionException("Attribution needs an installed label font or fallback.");
            if (primary < 0)
                throw new InvalidOperationException("Install the requested font or one of its fallback families.");

            using var layout = CreateLayout(factory, collection, families[primary], font.SizePixels, text, wrapWidth);
            DisableSystemFallback(factory, layout.Handle);
            var unsupported = new SortedSet<int>();
            var resolved = ImmutableArray.CreateBuilder<FontIdentity>();
            var runs = ImmutableArray.CreateBuilder<FontRun>();
            var indices = new int?[faces.Length];
            bool glyphFallback = false;
            int start = 0, current = primary;
            var elements = StringInfo.GetTextElementEnumerator(text);
            while (elements.MoveNext())
            {
                token.ThrowIfCancellationRequested();
                var element = elements.GetTextElement();
                int selected = primary;
                while (selected < faces.Length && !SupportsElement(faces[selected], element))
                    selected++;
                if (selected == faces.Length)
                {
                    // Leave the original cluster intact. The primary face's missing-glyph
                    // box and the diagnostic both remain visible, without implicit fallback.
                    selected = primary;
                    foreach (Rune rune in element.EnumerateRunes())
                        if (!Covers(faces[primary]!.Handle, rune))
                            unsupported.Add(rune.Value);
                }
                glyphFallback |= selected != primary;
                if (selected == current) continue;
                SetRun(elements.ElementIndex);
                current = selected;
            }
            SetRun(text.Length);
            token.ThrowIfCancellationRequested();

            const int getMetrics = 60;
            TextMetrics metrics;
            var measure = (delegate* unmanaged[Stdcall]<nint, TextMetrics*, int>)Methods(layout.Handle)[getMetrics];
            Check(measure(layout.Handle, &metrics));
            if (creditArea is { } area)
            {
                if (unsupported.Count != 0)
                    throw new AttributionException("Attribution contains unsupported characters. Choose a compatible label font.");
                if (metrics.Height + 2 * clearance > area.Bottom - area.Top || metrics.Width > wrapWidth)
                    throw new AttributionException(fitError);
                origin = new((float)area.Left + clearance, (float)area.Bottom - clearance - metrics.Height);
            }
            if (panelArea is { } content && placementGap is float spacing)
            {
                if (metrics.Width > wrapWidth || metrics.Height + 2 * labelInset > content.Bottom - content.Top)
                    throw new ArgumentException(labelFitError);
                float x = origin.X;
                if (x + metrics.Width + labelInset > content.Right)
                    x -= 2 * spacing + metrics.Width;
                origin = new(Math.Clamp(x, (float)content.Left + labelInset, (float)content.Right - labelInset - metrics.Width),
                    Math.Clamp(origin.Y, (float)content.Top + labelInset, (float)content.Bottom - labelInset - metrics.Height));
            }
            PixelBounds? ink = target == 0 ? null : DrawLabel(layout.Handle, metrics, target, origin, color, halo, token);
            if (placementGap.HasValue && panelArea is { } fitted && ink.HasValue && !fitted.Contains(ink.Value))
                throw new ArgumentException(labelFitError);
            if (creditArea is { } bounds && (ink == null || !bounds.Contains(ink.Value)))
                throw new AttributionException(fitError);
            return new(font, resolved.ToImmutable(), runs.ToImmutable(), primary != 0, glyphFallback, [.. unsupported],
                metrics.WidthIncludingTrailingWhitespace, metrics.Height)
            {
                InkBounds = ink,
                IsAttribution = creditArea.HasValue,
                MayClip = ink.HasValue && !new PixelBounds(0, 0, frame.Width, frame.Height).Contains(ink.Value)
            };

            void SetRun(int end)
            {
                if (end == start) return;
                if (indices[current] is not int index)
                {
                    indices[current] = index = resolved.Count;
                    resolved.Add(Identify(faces[current]!.Handle));
                }
                runs.Add(new(start, end - start, index));
                if (current != primary)
                {
                    const int setFontFamilyName = 31;
                    var set = (delegate* unmanaged[Stdcall]<nint, char*, TextRange, int>)Methods(layout.Handle)[setFontFamilyName];
                    fixed (char* name = families[current])
                        Check(set(layout.Handle, name, new TextRange((uint)start, (uint)(end - start))));
                }
                start = end;
            }
        }
        finally
        {
            foreach (var face in faces) face?.Dispose();
        }
    }

    private static PixelBounds DrawLabel(nint layout, TextMetrics metrics, nint target, Point origin,
        Rgba color, int halo, CancellationToken token)
    {
        const int getOverhangMetrics = 61, drawTextLayout = 28;
        const int roundingAllowance = 1;
        // DirectWrite overhangs are signed distances from the four layout edges.
        Rect overhang;
        Check(((delegate* unmanaged[Stdcall]<nint, Rect*, int>)Methods(layout)[getOverhangMetrics])(layout, &overhang));
        float padding = halo + roundingAllowance;
        var ink = new PixelBounds(origin.X - overhang.Left - padding, origin.Y - overhang.Top - padding,
            origin.X + (metrics.LayoutWidth + overhang.Right) + padding,
            origin.Y + (metrics.LayoutHeight + overhang.Bottom) + padding);

        var draw = (delegate* unmanaged[Stdcall]<nint, Point, nint, nint, uint, void>)Methods(target)[drawTextLayout];
        if (halo > 0)
        {
            // A bounded disk of offsets behind the same shaped glyphs. Keep the
            // foreground at the original subpixel origin, even at fractional zoom.
            byte contrast = (color.R * 299 + color.G * 587 + color.B * 114) >= 128000 ? (byte)0 : (byte)255;
            using var outline = Brush(target, new Rgba(contrast, contrast, contrast, color.A));
            for (int y = -halo; y <= halo; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = -halo; x <= halo; x++)
                    if ((x != 0 || y != 0) && x * x + y * y <= halo * halo)
                        draw(target, new(origin.X + x, origin.Y + y), layout, outline.Handle, 0);
            }
        }
        using var brush = Brush(target, color);
        draw(target, origin, layout, brush.Handle, 0);
        return ink;
    }

    private static bool SupportsElement(Owned? face, string element)
    {
        if (face == null) return false;
        foreach (Rune rune in element.EnumerateRunes())
            if (!Covers(face.Handle, rune)) return false;
        return true;
    }

    private static Owned CreateLayout(nint factory, nint collection, string family, float size, string text, float? wrapWidth)
    {
        const int createTextFormat = 15, setWordWrapping = 5, createTextLayout = 18;
        const uint noWrap = 1;
        const float layoutExtent = 1_000_000;
        nint format, layout;
        int hr;
        var create = (delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)Methods(factory)[createTextFormat];
        fixed (char* name = family, locale = TextLocale)
            hr = create(factory, name, collection, NormalWeight, NormalStyle, NormalStretch, size, locale, &format);
        using var owner = new Owned(hr, format);
        if (wrapWidth == null)
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Methods(format)[setWordWrapping])(format, noWrap));
        var build = (delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)Methods(factory)[createTextLayout];
        fixed (char* chars = text)
            hr = build(factory, chars, (uint)text.Length, format, wrapWidth ?? layoutExtent, layoutExtent, &layout);
        return new Owned(hr, layout);
    }

    private static void DisableSystemFallback(nint factory, nint layout)
    {
        // An empty custom mapping prevents DirectWrite from silently selecting an
        // unreported system font when no configured family covers the cluster.
        const int createFallbackBuilder = 27, createFallback = 5, setFontFallback = 78;
        using var builder = GetObject(factory, createFallbackBuilder);
        using var fallback = GetObject(builder.Handle, createFallback);
        using var extended = new Owned(Marshal.QueryInterface(layout, in TextLayout2, out var handle), handle);
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Methods(handle)[setFontFallback])(handle, fallback.Handle));
    }
}
