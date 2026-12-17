using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ThemeTests
{
    [Fact]
    public void DefaultThemeMatchesProvisionalPalette()
    {
        var project = ProjectTheme.CreateDefault();
        var theme = project.Current;
        Assert.Equal(theme, project.Defaults);
        Assert.Equal(new ThemeOverrides(), project.Overrides);
        Assert.Contains("provisional", theme.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new Rgba(32, 38, 37), theme.Background);
        Assert.Equal(new Rgba(48, 75, 85), theme.Water);
        Assert.Equal(new Rgba(72, 82, 74), theme.Contours);
        Assert.Equal(new Rgba(133, 133, 133), theme.Route);
        Assert.Equal(new Rgba(230, 70, 64), theme.Progress);
        Assert.Equal(new Rgba(247, 211, 107), theme.Landmark);
        Assert.Equal(new Rgba(247, 211, 107), theme.Activity);
        Assert.Equal(new Rgba(245, 245, 245), theme.Text);
        Assert.Equal(ActivityIcon.Hiking, theme.Icon);
    }

    [Fact]
    public void DefaultColorsRemainIndependentAcrossEditsRoundTripsAndNewProjects()
    {
        var project = ProjectTheme.CreateDefault();
        var original = project.Current;
        var edited = Sample;
        project.SetOverrides(new ThemeOverrides
        {
            Background = edited.Background, Water = edited.Water, Contours = edited.Contours,
            Route = edited.Route, Progress = edited.Progress, Landmark = edited.Landmark,
            Activity = edited.Activity, Text = edited.Text
        });
        var restored = JsonSerializer.Deserialize<ProjectTheme>(JsonSerializer.Serialize(project))!;
        Assert.Equal(original with
        {
            Background = edited.Background, Water = edited.Water, Contours = edited.Contours,
            Route = edited.Route, Progress = edited.Progress, Landmark = edited.Landmark,
            Activity = edited.Activity, Text = edited.Text
        }, restored.Current);
        Assert.Equal(original, ProjectTheme.CreateDefault().Current);
        restored.SetOverrides(new());
        Assert.Equal(original, restored.Current);
    }

    // Deliberately distinct synthetic values to catch swapped fields.
    private static MapTheme Sample => new()
    {
        SchemaVersion = MapTheme.CurrentVersion,
        Name = "Lakes",
        Background = new(1, 2, 3),
        Water = new(4, 5, 6, 0),
        Contours = new(7, 8, 9, 128),
        Route = new(10, 11, 12),
        Progress = new(13, 14, 15),
        Landmark = new(16, 17, 18),
        Activity = new(19, 20, 21),
        Text = new(22, 23, 24),
        TitleFont = new("Title Family", 32),
        LabelFont = new("Label Family", 15.5f),
        RouteWidthPixels = 4.25f,
        ProgressWidthPixels = 5,
        Icon = ActivityIcon.Canoe,
        ActivitySizePixels = 26,
        StarSizePixels = 19
    };

    [Fact]
    public void IntroAndMinimapObserveTheSameEditsWhileOtherProjectsAndSnapshotsStayIndependent()
    {
        var basis = Sample;
        var project = new ProjectTheme(basis, new());
        var other = new ProjectTheme(basis, new());
        var snapshot = project.Current;
        var intro = snapshot;
        var minimap = snapshot;
        project.Changed += (_, _) => intro = project.Current;
        project.Changed += (_, _) => minimap = project.Current;

        var edits = new ThemeOverrides { Icon = ActivityIcon.Hiking, RouteWidthPixels = 8 };
        project.SetOverrides(edits);
        Assert.Same(intro, minimap);
        Assert.Equal(ActivityIcon.Hiking, intro.Icon);
        Assert.Equal(8, minimap.RouteWidthPixels);

        var replacement = basis with { Route = new Rgba(100, 60, 20), RouteWidthPixels = 12 };
        project.SetDefaults(replacement);
        Assert.Same(intro, minimap);
        Assert.Equal(replacement.Route, intro.Route);
        Assert.Equal(8, minimap.RouteWidthPixels);
        Assert.Equal(basis, snapshot);
        Assert.Equal(basis, other.Current);

        project.SetOverrides(edits with { RouteWidthPixels = null });
        Assert.Equal(12, intro.RouteWidthPixels);
        Assert.Equal(ActivityIcon.Hiking, minimap.Icon);
    }

    [Fact]
    public void ReusableThemeAndProjectRoundTripSeparatelyWithoutFlatteningInheritance()
    {
        string json = JsonSerializer.Serialize(Sample);
        Assert.Contains("\"Canoe\"", json);
        Assert.Equal(Sample, JsonSerializer.Deserialize<MapTheme>(json));

        var edits = new ThemeOverrides
        {
            Progress = new(0, 0, 0, 0), LabelFont = new("Other", 14.75f), Icon = ActivityIcon.Vehicle
        };
        string saved = JsonSerializer.Serialize(new ProjectTheme(Sample, edits));
        Assert.DoesNotContain("\"Current\"", saved);
        var reopened = JsonSerializer.Deserialize<ProjectTheme>(saved)!;
        Assert.Equal(Sample, reopened.Defaults);
        Assert.Equal(edits, reopened.Overrides);
        Assert.Equal(new Rgba(0, 0, 0, 0), reopened.Current.Progress);
        Assert.Equal(edits.LabelFont, reopened.Current.LabelFont);
        reopened.SetDefaults(Sample with { StarSizePixels = 40 });
        Assert.Equal(40, reopened.Current.StarSizePixels);
        Assert.Equal(ActivityIcon.Vehicle, reopened.Current.Icon);
    }

    [Fact]
    public void ExplicitUprightOverrideSurvivesRoundTripAndResetRestoresDirection()
    {
        var project = new ProjectTheme(Sample with { OrientMarker = true }, new() { OrientMarker = false });
        var reopened = JsonSerializer.Deserialize<ProjectTheme>(JsonSerializer.Serialize(project))!;
        Assert.False(reopened.Current.OrientMarker);
        reopened.SetOverrides(new());
        Assert.True(reopened.Current.OrientMarker);
    }

    [Fact]
    public void EveryStyleFieldCanBeOverriddenAndReset()
    {
        var edits = new ThemeOverrides
        {
            Background = new(30, 31, 32), Water = new(33, 34, 35), Contours = new(36, 37, 38),
            Route = new(39, 40, 41), Progress = new(42, 43, 44), Landmark = new(45, 46, 47),
            Activity = new(48, 49, 50), Text = new(51, 52, 53),
            TitleFont = new("Title B", 24), LabelFont = new("Label B", 16),
            RouteWidthPixels = 3, RouteCap = StrokeCap.Round, RouteJoin = StrokeJoin.Bevel,
            ProgressWidthPixels = 2, Icon = ActivityIcon.Vehicle,
            ActivitySizePixels = 27, StarSizePixels = 18, OrientMarker = true
        };
        var project = new ProjectTheme(Sample, edits);
        foreach (var field in typeof(ThemeOverrides).GetProperties())
        {
            var target = typeof(MapTheme).GetProperty(field.Name)!;
            Assert.Equal(field.GetValue(edits), target.GetValue(project.Current));
        }
        project.SetOverrides(new());
        Assert.Equal(Sample, project.Current);
    }

    [Fact]
    public void FailedAndRedundantEditsDoNotMutateOrNotify()
    {
        var project = new ProjectTheme(Sample, new() { RouteWidthPixels = 3 });
        var previous = project.Current;
        int notifications = 0;
        project.Changed += (_, _) => notifications++;
        project.SetDefaults(Sample);
        project.SetOverrides(new() { RouteWidthPixels = 3 });
        Assert.Throws<NotSupportedException>(() => project.SetDefaults(Sample with { SchemaVersion = MapTheme.CurrentVersion + 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => project.SetDefaults(Sample with { RouteWidthPixels = 0 }));
        Assert.Throws<ArgumentException>(() => project.SetOverrides(new() { TitleFont = new(" ", 12) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => project.SetOverrides(new() { Icon = (ActivityIcon)99 }));
        foreach (float size in new[] { 0, -1, float.NaN, float.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() => project.SetOverrides(new() { StarSizePixels = size }));
        Assert.Same(previous, project.Current);
        Assert.Equal(Sample, project.Defaults);
        Assert.Equal(3, project.Overrides.RouteWidthPixels);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void RejectsUnsupportedOrIncompleteThemeDocuments()
    {
        Assert.Throws<ArgumentException>(() => JsonSerializer.Serialize(Sample with { Name = " " }));
        var theme = JsonSerializer.SerializeToNode(Sample)!.AsObject();
        theme["SchemaVersion"] = MapTheme.CurrentVersion + 1;
        Assert.Throws<NotSupportedException>(() => theme.Deserialize<MapTheme>());
        theme.Remove("SchemaVersion");
        Assert.Throws<JsonException>(() => theme.Deserialize<MapTheme>());
        theme["SchemaVersion"] = MapTheme.CurrentVersion;
        theme["Water"]!.AsObject().Remove("G");
        Assert.Throws<JsonException>(() => theme.Deserialize<MapTheme>());
        theme["Water"] = JsonNode.Parse("""{"R":1,"G":2,"B":3}""");
        Assert.Equal(255, theme.Deserialize<MapTheme>()!.Water.A);
        theme["Water"]!["R"] = 256;
        Assert.Throws<JsonException>(() => theme.Deserialize<MapTheme>());
    }
}
