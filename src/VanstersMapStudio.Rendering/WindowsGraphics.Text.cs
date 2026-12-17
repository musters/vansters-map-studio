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
    private const int MaxLabelLength = 4096;
    private static readonly Guid TextLayout2 = new("1093C18F-8D5E-43F0-B064-0917311B525E");

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct TextRange(uint Start, uint Length);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct TextMetrics(float Left, float Top, float Width, float WidthIncludingTrailingWhitespace,
        float Height, float LayoutWidth, float LayoutHeight, uint MaxBidiReorderingDepth, uint LineCount);

    internal static TextMeasurement Text(nint factory, string text, ThemeFont font, CancellationToken token,
        nint target = 0, Point origin = default, Rgba color = default)
    {
        ArgumentNullException.ThrowIfNull(font);
        font.Validate();
        ArgumentException.ThrowIfNullOrEmpty(text);
        if (text.Length > MaxLabelLength || text.Contains('\0'))
            throw new ArgumentException($"Use at most {MaxLabelLength} UTF-16 units and no null characters.");

        using var collection = SystemFonts(factory);
        var families = font.SearchOrder.ToArray();
        var faces = new Owned?[families.Length];
        try
        {
            for (int i = 0; i < families.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                faces[i] = Match(collection.Handle, families[i]);
            }
            int primary = Array.FindIndex(faces, face => face != null);
            if (primary < 0)
                throw new InvalidOperationException("Install the requested font or one of its fallback families.");

            using var layout = CreateLayout(factory, collection.Handle, families[primary], font.SizePixels, text);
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

            const int getMetrics = 60, drawTextLayout = 28;
            TextMetrics metrics;
            var measure = (delegate* unmanaged[Stdcall]<nint, TextMetrics*, int>)Methods(layout.Handle)[getMetrics];
            Check(measure(layout.Handle, &metrics));
            if (target != 0)
            {
                using var brush = Brush(target, color);
                var draw = (delegate* unmanaged[Stdcall]<nint, Point, nint, nint, uint, void>)Methods(target)[drawTextLayout];
                draw(target, origin, layout.Handle, brush.Handle, 0);
            }
            return new(font, resolved.ToImmutable(), runs.ToImmutable(), primary != 0, glyphFallback, [.. unsupported],
                metrics.WidthIncludingTrailingWhitespace, metrics.Height);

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

    private static bool SupportsElement(Owned? face, string element)
    {
        if (face == null) return false;
        foreach (Rune rune in element.EnumerateRunes())
            if (!Covers(face.Handle, rune)) return false;
        return true;
    }

    private static Owned CreateLayout(nint factory, nint collection, string family, float size, string text)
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
        Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Methods(format)[setWordWrapping])(format, noWrap));
        var build = (delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)Methods(factory)[createTextLayout];
        fixed (char* chars = text)
            hr = build(factory, chars, (uint)text.Length, format, layoutExtent, layoutExtent, &layout);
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
