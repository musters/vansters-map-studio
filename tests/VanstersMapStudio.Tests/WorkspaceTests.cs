using System.IO;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class WorkspaceTests
{
    [Fact]
    public async Task WorkspaceFollowsImportEditingReopenAndProjectReplacement()
    {
        var folder = Directory.CreateTempSubdirectory("Workspace");
        try
        {
            var path = Path.Combine(folder.FullName, "Trip.vmsproj");
            var input = Path.Combine(folder.FullName, "route.gpx");
            await File.WriteAllTextAsync(input, """
                <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1" creator="Test">
                  <trk><trkseg><trkpt lat="46" lon="-75"/><trkpt lat="46" lon="-75"/>
                    <trkpt lat="46.001" lon="-74.999"/></trkseg></trk>
                </gpx>
                """);
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            var draft = new NewProjectViewModel { Name = "Trip", Title = "Lake", Region = "Ontario" };
            Assert.True(shell.CreateProject(draft, () => true));
            Assert.Null(shell.WorkspacePreview);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.ImportRecordingAsync(input), shell.SaveStatus);
            Assert.Equal(AssetKind.Gpx, Assert.Single(shell.WorkspaceAssets).Kind);
            var original = Assert.IsType<MapViewportViewModel>(shell.WorkspacePreview);
            await original.ResizeAsync(new(480, 270));
            await original.LoadAsync();
            Assert.NotNull(original.Image);
            Assert.False(original.CanEditStroke);
            Assert.True(original.ShowIntroCamera);
            original.IntroFrame = 410;
            original.Play();
            shell.ChooseIntroLength(true);
            shell.ApplyOutput();
            Assert.False(original.IsPlaying);
            Assert.Null(original.Image);
            var shorter = Assert.IsType<MapViewportViewModel>(shell.WorkspacePreview);
            Assert.Equal(299, shorter.LastIntroFrame);
            Assert.Equal(299, shorter.IntroFrame);
            shell.CollapsePositions();
            Assert.NotSame(shorter, shell.WorkspacePreview);
            shell.SuspendWorkspace();
            Assert.Null(shell.WorkspacePreview);
            using (var editor = shell.CreateViewport())
            {
                await editor.ResizeAsync(new(400, 240));
                await editor.LoadAsync();
                editor.WidthText = "14";
                await editor.ApplyStrokeAsync();
            }
            shell.RefreshWorkspace(125);
            Assert.Equal("14", shell.WorkspacePreview!.WidthText);
            Assert.Equal(125, shell.WorkspacePreview.IntroFrame);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.Equal(0, shell.WorkspacePreview!.IntroFrame);
            Assert.False(shell.HasUnsavedProject);
            Assert.True(shell.CreateProject(draft, () => true));
            Assert.Empty(shell.WorkspaceAssets);
            Assert.Null(shell.WorkspacePreview);
        }
        finally { folder.Delete(true); }
    }
}
