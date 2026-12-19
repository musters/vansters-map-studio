using System;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class OverlayPlacementTests
{
    private static readonly FrameSize Uhd = new(3840, 2160);

    [Theory]
    [InlineData(960, 720, 8.3)]
    [InlineData(1052, 789, 10.0)]
    public void NativeScaleReportsTheFullFrameFraction(int width, int height, double expected)
    {
        var p = OverlayPlacement.Calculate(new(width, height), Uhd, SafeMargins.Default, 100, 0, 0);
        Assert.Equal(width, p.Width);
        Assert.Equal(height, p.Height);
        Assert.Equal(expected, Math.Round(p.AreaPercent, 1));
        Assert.Equal(192, p.Left);
        Assert.Equal(2052 - height, p.Top);
    }

    [Theory]
    [InlineData(960, 720)]
    [InlineData(721, 961)]
    [InlineData(4000, 3000)]
    public void SuggestedSizePreservesAspectAndMovesWithinFractionalMargins(int width, int height)
    {
        var margins = new SafeMargins(15, 7.25);
        var action = margins.Action(Uhd);
        var p = OverlayPlacement.Calculate(new(width, height), Uhd, margins, null, 100, 100);
        Assert.Equal(10, p.AreaPercent, 8);
        Assert.Equal((double)width / height, p.Width / p.Height, 8);
        Assert.Equal(action.Right, p.Left + p.Width, 8);
        Assert.Equal(action.Top, p.Top, 8);
    }

    [Theory]
    [InlineData(10000, 100)]
    [InlineData(100, 10000)]
    public void SafeAreaLimitsBothSuggestedAndExplicitSize(int width, int height)
    {
        var margins = new SafeMargins(20, 15);
        var source = new FrameSize(width, height);
        var p = OverlayPlacement.Calculate(source, Uhd, margins, null, 50, 50);
        Assert.Equal(p, OverlayPlacement.Calculate(source, Uhd, margins, 200, 50, 50));
        Assert.True(p.AreaPercent < 10);
        Assert.Equal(1920, p.Left + p.Width / 2, 8);
        Assert.Equal(1080, p.Top + p.Height / 2, 8);
        Assert.True(p.Width <= 2688 && p.Height <= 1512);
    }
}
