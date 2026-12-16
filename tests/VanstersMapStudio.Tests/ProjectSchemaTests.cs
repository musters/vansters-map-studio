using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ProjectSchemaTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Migration ");
    private readonly ResourceLimits _limits = new(new AppSettings());
    private readonly ProjectStorage _storage = new();
    private string Destination => Path.Combine(_temp.FullName, "Lake.vmsproj");
    private string Pending => Destination + ".11111111111111111111111111111111.pending";
    public void Dispose() => _temp.Delete(true);

    // Fixed v1 wire data, independent of the current writer.
    private const string Legacy = """
        {
          "Name":"Lac Écho","Activity":"Canoeing","Title":"Loop","Region":"North","Date":"2026-07-02",
          "Grid":{"Zone":18,"Hemisphere":"North"},"RouteSegments":[],
          "Theme":{
            "Defaults":{
              "SchemaVersion":1,"Name":"Test",
              "Background":{"R":32,"G":38,"B":37},"Water":{"R":48,"G":75,"B":85},
              "Contours":{"R":72,"G":82,"B":74},"Route":{"R":133,"G":133,"B":133},
              "Progress":{"R":230,"G":70,"B":64},"Landmark":{"R":247,"G":211,"B":107},
              "Activity":{"R":247,"G":211,"B":107},"Text":{"R":245,"G":245,"B":245},
              "TitleFont":{"Family":"Segoe UI","SizePixels":48},
              "LabelFont":{"Family":"Segoe UI","SizePixels":32},
              "RouteWidthPixels":8,"ProgressWidthPixels":8,"Icon":"Hiking",
              "ActivitySizePixels":48,"StarSizePixels":32
            },
            "Overrides":{"Icon":"Canoe","RouteWidthPixels":3.75}
          },
          "Sources":[{
            "Id":"01234567-89ab-cdef-0123-456789abcdef","Origin":"UserRecording",
            "Provider":"Creator","DatasetVersion":"1","Licence":"Original",
            "Attribution":"Creator","AcquiredOn":"2026-07-02","PermittedUse":"Personal"
          }],
          "Assets":[{
            "Id":"12345678-90ab-cdef-0123-456789abcdef","Kind":"Gpx",
            "SourceId":"01234567-89ab-cdef-0123-456789abcdef",
            "RelativePath":"Assets/Tracks/sample.gpx","ByteCount":3,
            "Sha256":"BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"
          }],
          "Approvals":[],"Version":1
        }
        """;

    [Fact]
    public async Task LegacyRecoveryPreservesFieldsAndSourceFileAndUpgradesOnlyTheCopy()
    {
        Directory.CreateDirectory(Path.Combine(_temp.FullName, "Assets", "Tracks"));
        await File.WriteAllBytesAsync(Path.Combine(_temp.FullName, "Assets", "Tracks", "sample.gpx"), "abc"u8.ToArray());
        await File.WriteAllTextAsync(Pending, Legacy);
        var saved = await _storage.RecoverAsync(Pending, _limits);
        Assert.Equal(Legacy, await File.ReadAllTextAsync(Pending));
        Assert.False(File.Exists(Destination));

        var original = await ReadAsync(Legacy);
        string json = await File.ReadAllTextAsync(saved.Path);
        var migrated = await ReadAsync(json);
        Assert.Equal(2, JsonNode.Parse(json)!["Version"]!.GetValue<int>());
        Assert.NotEqual(Guid.Empty, migrated.ProjectId);
        Assert.Equal(migrated.ProjectId, (await ReadAsync(json)).ProjectId);
        Assert.Equal("Lac Écho", migrated.Name);
        Assert.Equal(original.Grid, migrated.Grid);
        Assert.Equal(original.Theme.Defaults, migrated.Theme.Defaults);
        Assert.Equal(original.Theme.Overrides, migrated.Theme.Overrides);
        Assert.Equal(3.75f, migrated.Theme.Current.RouteWidthPixels);
        Assert.Equal(Assert.Single(original.Sources), Assert.Single(migrated.Sources));
        Assert.Equal(Assert.Single(original.Assets), Assert.Single(migrated.Assets));
    }

    [Fact]
    public async Task OpenMigratesInMemoryAndSavePersistsTheSameAssignedIdentity()
    {
        Directory.CreateDirectory(Path.Combine(_temp.FullName, "Assets", "Tracks"));
        await File.WriteAllBytesAsync(Path.Combine(_temp.FullName, "Assets", "Tracks", "sample.gpx"), "abc"u8.ToArray());
        await File.WriteAllTextAsync(Destination, Legacy);
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(Destination, () => false), shell.OpenError);
        var id = shell.Project!.ProjectId;
        Assert.Contains("upgrade", shell.SaveStatus);
        Assert.Equal(Legacy, await File.ReadAllTextAsync(Destination));
        Assert.True(await shell.SaveProjectAsync(Destination), shell.SaveStatus);
        var reopened = await _storage.OpenAsync(Destination, _limits);
        Assert.False(reopened.WasMigrated);
        Assert.Equal(id, reopened.Project.ProjectId);
        Assert.Equal(3.75f, reopened.Project.Theme.Current.RouteWidthPixels);
    }

    [Fact]
    public async Task CurrentRecoveryPreservesIdentityAndExactOriginalFormatting()
    {
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Loop", "North");
        var saved = await _storage.SaveAsync(project, Destination, _limits);
        await _storage.SaveAsync(project, Destination, _limits, saved);
        string compact = JsonNode.Parse(await File.ReadAllTextAsync(Destination))!.ToJsonString();
        await File.WriteAllTextAsync(Pending, compact);

        var copy = await _storage.RecoverAsync(Pending, _limits);
        Assert.Equal(compact, await File.ReadAllTextAsync(copy.Path));
        Assert.Equal(project.ProjectId, (await ReadAsync(compact)).ProjectId);
    }

    [Fact]
    public async Task FutureFormatCannotBeReplacedEvenWithMatchingReceipt()
    {
        const string future = """{"NewData":[1,2,3],"Version":99}""";
        await File.WriteAllTextAsync(Destination, future);
        await File.WriteAllTextAsync(Pending, future);
        var receipt = new SavedProjectFile(Destination, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(future))));
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Hike", "East");
        await Assert.ThrowsAsync<FutureProjectVersionException>(() =>
            _storage.SaveAsync(project, Destination, _limits, receipt));
        await Assert.ThrowsAsync<FutureProjectVersionException>(() => _storage.RecoverAsync(Pending, _limits));
        Assert.Equal(future, await File.ReadAllTextAsync(Destination));
        Assert.Equal(future, await File.ReadAllTextAsync(Pending));
        Assert.Equal(2, _temp.GetFiles().Length);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"Version":0}""")]
    [InlineData("""{"Version":-1}""")]
    [InlineData("""{"Version":"1"}""")]
    [InlineData("""{"Version":1.5}""")]
    public async Task InvalidVersionIsRejected(string json) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(json));

    [Fact]
    public async Task AmbiguousOrMissingIdentityIsRejected()
    {
        var node = JsonNode.Parse(Legacy)!;
        node["ProjectId"] = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(node.ToJsonString()));
        node["Version"] = 2;
        node["ProjectId"] = Guid.Empty;
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(node.ToJsonString()));
        node.AsObject().Remove("ProjectId");
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(node.ToJsonString()));
        await Assert.ThrowsAsync<JsonException>(() => ReadAsync("""{"Version":2,"Version":1}"""));
    }

    private async Task<ProjectDocument> ReadAsync(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await ProjectSchema.ReadAsync(stream, _limits, default);
    }
}
