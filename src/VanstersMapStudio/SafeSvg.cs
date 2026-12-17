using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio;

// Interpret a small, inert SVG subset. No XAML, CSS, URIs, fonts or external resources.
internal static class SafeSvg
{
    private const string Namespace = "http://www.w3.org/2000/svg";
    private const int MaximumShapes = 256, MaximumPoints = 1024, MaximumCharacters = 65536;
    private const double MaximumCoordinate = 4096, Dpi = 96;

    public static IconImage Decode(byte[] bytes, ResourceLimits limits, CancellationToken token)
    {
        // WPF offscreen drawing requires an STA. Only immutable pixel bytes leave it.
        var completion = new TaskCompletionSource<IconImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { completion.SetResult(Rasterize(bytes, limits, token)); }
            catch (Exception error) { completion.SetException(error); }
            finally { System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown(); }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task.GetAwaiter().GetResult();
    }

    private static InvalidDataException Unsupported() =>
        new("Use a simple SVG with integer width and height, solid fills and only rect, circle or polygon elements.");

    private static IconImage Rasterize(byte[] bytes, ResourceLimits limits, CancellationToken token)
    {
        using var xml = XmlReader.Create(new MemoryStream(bytes, writable: false), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumCharacters,
            IgnoreComments = true, IgnoreWhitespace = true
        });
        var visual = new DrawingVisual();
        int width = 0, height = 0, count = 0, points = 0;
        using (var drawing = visual.RenderOpen())
        {
            while (xml.Read())
            {
                token.ThrowIfCancellationRequested();
                if (xml.NodeType is XmlNodeType.XmlDeclaration or XmlNodeType.EndElement) continue;
                if (xml.NodeType != XmlNodeType.Element || xml.NamespaceURI != Namespace || xml.Depth > 1)
                    throw Unsupported();
                string shape = xml.LocalName;
                if (xml.Depth == 0)
                {
                    if (shape != "svg") throw Unsupported();
                    Allow("xmlns", "width", "height", "viewBox");
                    width = Dimension("width");
                    height = Dimension("height");
                    IconDecoder.CheckSize(width, height, limits);
                    if (xml.GetAttribute("viewBox") is string box &&
                        box != FormattableString.Invariant($"0 0 {width} {height}")) throw Unsupported();
                    continue;
                }
                if (++count > MaximumShapes) throw Unsupported();
                var brush = Fill(xml.GetAttribute("fill") ?? "#000000");
                switch (shape)
                {
                    case "rect":
                        Allow("x", "y", "width", "height", "fill");
                        drawing.DrawRectangle(brush, null, new Rect(Value("x"), Value("y"),
                            Positive("width"), Positive("height")));
                        break;
                    case "circle":
                        Allow("cx", "cy", "r", "fill");
                        double radius = Positive("r");
                        drawing.DrawEllipse(brush, null, new Point(Value("cx"), Value("cy")), radius, radius);
                        break;
                    case "polygon":
                        Allow("points", "fill");
                        string[] values = (xml.GetAttribute("points") ?? "").Split(
                            new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        points += values.Length / 2;
                        if (values.Length < 6 || values.Length % 2 != 0 || points > MaximumPoints) throw Unsupported();
                        var polygon = new StreamGeometry { FillRule = FillRule.Nonzero };
                        using (var path = polygon.Open())
                        {
                            path.BeginFigure(new Point(Number(values[0]), Number(values[1])), true, true);
                            for (int i = 2; i < values.Length; i += 2)
                                path.LineTo(new Point(Number(values[i]), Number(values[i + 1])), false, false);
                        }
                        drawing.DrawGeometry(brush, null, polygon);
                        break;
                    default: throw Unsupported();
                }
            }
        }
        if (count == 0) throw Unsupported();
        var target = new RenderTargetBitmap(width, height, Dpi, Dpi, PixelFormats.Pbgra32);
        target.Render(visual);
        return IconDecoder.Pixels(target, limits);

        void Allow(params string[] attributes)
        {
            while (xml.MoveToNextAttribute())
                if (Array.IndexOf(attributes, xml.Name) < 0) throw Unsupported();
            xml.MoveToElement();
        }

        int Dimension(string key) => int.TryParse(xml.GetAttribute(key), NumberStyles.None,
            CultureInfo.InvariantCulture, out int value) ? value : throw Unsupported();
        double Value(string key) => Number(xml.GetAttribute(key) ?? "0");
        double Positive(string key) => Value(key) is > 0 and var value ? value : throw Unsupported();
    }

    private static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && Math.Abs(value) <= MaximumCoordinate ? value : throw Unsupported();

    private static Brush Fill(string fill)
    {
        if (fill.Length is not (4 or 7) || fill[0] != '#' ||
            fill.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF".AsSpan()) >= 0) throw Unsupported();
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fill));
    }
}
