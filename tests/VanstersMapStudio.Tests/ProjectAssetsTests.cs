using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ProjectAssetsTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Vms assets ");
    private string Root => Path.Combine(_temp.FullName, "project");
    private string Outside => Path.Combine(_temp.FullName, "outside");
    private string Sentinel => Path.Combine(Outside, "original.txt");

    public ProjectAssetsTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Assets"));
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Sentinel, "untouched");
    }

    public void Dispose() => _temp.Delete(recursive: true);

    [Fact]
    public async Task NestedReferencesSurviveMovingProjectAndCannotOverwrite()
    {
        const string reference = "Assets/Maps/Québec/trail.txt";
        using (var files = new ProjectAssets(Root))
        {
            await using (var output = files.CreateNew(reference))
                await output.WriteAsync(Encoding.UTF8.GetBytes("trail"));
            Assert.Throws<IOException>(() => files.CreateNew(reference));
        }

        string moved = Path.Combine(_temp.FullName, "moved");
        Directory.Move(Root, moved);
        using var reopened = new ProjectAssets(moved);
        using var reader = new StreamReader(reopened.OpenRead(@"Assets\Maps\Québec\trail.txt"));
        Assert.Equal("trail", await reader.ReadToEndAsync());
    }

    [Theory]
    [InlineData("../outside/original.txt")]
    [InlineData(@"Assets\..\..\outside\original.txt")]
    [InlineData(@"Assets/Maps\../file.txt")]
    [InlineData("Assets/./file.txt")]
    [InlineData(@"Assets\.. \original.txt")]
    [InlineData("Assets//file.txt")]
    [InlineData(@"Assets\C:\file.txt")]
    [InlineData(@"C:relative.txt")]
    [InlineData(@"\Windows\file.txt")]
    [InlineData(@"\\server\share\file.txt")]
    [InlineData(@"\\?\C:\file.txt")]
    [InlineData("Assets/map.png:stream")]
    [InlineData("Assets/NUL.txt")]
    [InlineData("Assets/COM1")]
    [InlineData("Assets/file\u0000.txt")]
    [InlineData("AssetsOther/file.txt")]
    public void UnsafeReferencesCannotReadOrWrite(string reference)
    {
        using var files = new ProjectAssets(Root);
        RejectBoth(files, reference);
        Assert.Equal("untouched", File.ReadAllText(Sentinel));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(Root, "Assets")));
    }

    [Fact]
    public void UserSelectedAbsolutePathsAreNotManagedReferences()
    {
        using var files = new ProjectAssets(Root);
        RejectBoth(files, Sentinel);
        RejectBoth(files, Path.Combine(Root, "Assets", "file.txt"));
        Assert.Equal("untouched", File.ReadAllText(Sentinel));
    }

    [Fact]
    public void JunctionCannotReadOverwriteOrCreateOutsideProject()
    {
        MakeLink(@"mklink /J project\Assets\link outside");
        string link = Path.Combine(Root, "Assets", "link");
        try
        {
            Assert.True(File.Exists(Path.Combine(link, "original.txt")));
            using var files = new ProjectAssets(Root);
            RejectBoth(files, "Assets/link/original.txt");
            Assert.Throws<IOException>(() => files.CreateNew("Assets/link/new.txt"));
            Assert.Throws<IOException>(() => files.CreateNew("Assets/link/nested/new.txt"));
            Assert.Equal("untouched", File.ReadAllText(Sentinel));
            Assert.Single(Directory.EnumerateFileSystemEntries(Outside));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void RechecksPathWhenARealFolderIsReplacedByAJunction()
    {
        using var files = new ProjectAssets(Root);
        const string reference = "Assets/maps/original.txt";
        using (var output = files.CreateNew(reference))
            output.WriteByte(1);
        using (var input = files.OpenRead(reference))
            Assert.Equal(1, input.ReadByte());

        string maps = Path.Combine(Root, "Assets", "maps");
        Directory.Move(maps, Path.Combine(Root, "Assets", "old"));
        MakeLink(@"mklink /J project\Assets\maps outside");
        try
        {
            RejectBoth(files, reference);
            Assert.Throws<IOException>(() => new ProjectAssets(maps));
            Assert.Equal("untouched", File.ReadAllText(Sentinel));
        }
        finally { Directory.Delete(maps); }
    }

    [Fact]
    public void ExternalHardLinkCannotExposeOriginal()
    {
        MakeLink(@"mklink /H project\Assets\copy.txt outside\original.txt");
        using var files = new ProjectAssets(Root);
        RejectBoth(files, "Assets/copy.txt");
        Assert.Equal("untouched", File.ReadAllText(Sentinel));
    }

    private static void RejectBoth(ProjectAssets files, string reference)
    {
        Assert.Throws<IOException>(() => files.OpenRead(reference));
        Assert.Throws<IOException>(() => files.CreateNew(reference));
    }

    private void MakeLink(string command)
    {
        // Fixed fixture names relative to a fresh test directory. No project input.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = _temp.FullName, UseShellExecute = false, CreateNoWindow = true,
            Arguments = "/d /c " + command
        };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
