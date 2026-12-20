using System;

namespace VanstersMapStudio.Core.Rendering;

public readonly record struct PixelBounds(double Left, double Top, double Right, double Bottom)
{
    public bool Intersects(PixelBounds other) => Left < other.Right && Right > other.Left &&
        Top < other.Bottom && Bottom > other.Top;

    public bool Contains(PixelBounds other) => other.Left >= Left && other.Top >= Top &&
        other.Right <= Right && other.Bottom <= Bottom;
}

// Each percentage is an inset on each edge, relative to that axis.
// Preserve fractional edges until rasterization, even on odd-sized frames.
public sealed record SafeMargins
{
    public static SafeMargins Default { get; } = new(10, 5);
    public double TitlePercent { get; }
    public double ActionPercent { get; }

    public SafeMargins(double titlePercent, double actionPercent)
    {
        if (!double.IsFinite(titlePercent) || !double.IsFinite(actionPercent) ||
            actionPercent < 0 || titlePercent >= 50 || actionPercent > titlePercent)
            throw new ArgumentException("Use percentages from 0 to less than 50. The action margin must not exceed the title margin.");
        TitlePercent = titlePercent;
        ActionPercent = actionPercent;
    }

    public PixelBounds Title(FrameSize size) => Inset(size, TitlePercent);
    public PixelBounds Action(FrameSize size) => Inset(size, ActionPercent);

    private static PixelBounds Inset(FrameSize size, double percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        double x = size.Width * percent / 100;
        double y = size.Height * percent / 100;
        return new(x, y, size.Width - x, size.Height - y);
    }
}
