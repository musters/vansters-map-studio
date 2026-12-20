using System;
using System.Collections.Generic;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class AdventureProjectTests
{
    private static NewProjectViewModel Draft() => new()
    {
        Name = "  Ontario 2026 ", Title = " Lake loop ", Region = " Temagami "
    };

    [Theory]
    [InlineData(AdventureActivity.Hiking, ActivityIcon.Hiking, "Hiking")]
    [InlineData(AdventureActivity.Canoeing, ActivityIcon.Canoe, "Canoeing")]
    [InlineData(AdventureActivity.RoadTrip, ActivityIcon.Vehicle, "Road trip")]
    public void OpensEmptyProjectWithIndependentTheme(AdventureActivity activity, ActivityIcon icon, string label)
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        var draft = Draft();
        draft.Activity = activity;
        var changes = new List<string?>();
        shell.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Null(shell.Project);
        Assert.True(shell.CreateProject(draft, () => throw new Exception("No project to replace.")));
        var project = Assert.IsType<AdventureProject>(shell.Project);
        Assert.Contains(nameof(shell.Project), changes);
        Assert.Equal("Ontario 2026", project.Name);
        Assert.Equal("Lake loop", project.Title);
        Assert.Equal("Temagami", project.Region);
        Assert.Equal(activity, project.Activity);
        Assert.Equal(label, shell.ActivityName);
        Assert.Null(project.Date);
        Assert.Empty(project.RouteSegments);
        Assert.Equal(ProjectTheme.CreateDefault().Defaults with { Icon = icon }, project.Theme.Current);
        project.Theme.SetOverrides(new() { RouteWidthPixels = 20 });
        draft.Date = " 2024-02-29 ";
        Assert.True(shell.CreateProject(draft, () => true));
        Assert.NotSame(project, shell.Project);
        Assert.Equal(new DateOnly(2024, 2, 29), shell.Project!.Date);
        Assert.Equal(ProjectTheme.CreateDefault().Current.RouteWidthPixels, shell.Project.Theme.Current.RouteWidthPixels);
    }

    [Fact]
    public void RejectsInvalidInputBeforeAskingToDiscardAndHonorsCancellation()
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(Draft(), () => false));
        var original = shell.Project;
        foreach (Action<NewProjectViewModel> change in new Action<NewProjectViewModel>[]
        {
            d => d.Name = " ", d => d.Title = "", d => d.Region = " ",
            d => d.Title = new string('t', MapLabels.MaxHeadingLength + 1), d => d.Region = "West\0East",
            d => d.Activity = (AdventureActivity)99, d => d.Date = "2025-02-29", d => d.Date = "01/02/2025"
        })
        {
            var invalid = Draft();
            change(invalid);
            Assert.False(shell.CreateProject(invalid, () => throw new Exception("Invalid draft.")));
            Assert.False(string.IsNullOrWhiteSpace(invalid.Error));
            Assert.Same(original, shell.Project);
        }

        var replacement = Draft();
        replacement.Activity = AdventureActivity.RoadTrip;
        Assert.False(shell.CreateProject(replacement, () => false));
        Assert.Same(original, shell.Project);
        Assert.Equal("Hiking", shell.ActivityName);
    }
}
