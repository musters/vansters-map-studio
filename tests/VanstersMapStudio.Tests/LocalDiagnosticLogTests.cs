using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class LocalDiagnosticLogTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("VmsLogTests-");

    [Theory]
    [InlineData(DiagnosticEvent.ImportFailed, "VMS-IMPORT-")]
    [InlineData(DiagnosticEvent.ExportFailed, "VMS-EXPORT-")]
    public async Task FailureProvidesSafeCorrelatedGuidance(DiagnosticEvent kind, string prefix)
    {
        var directory = Path.Combine(_folder.FullName, "PrivateName-46.12345");
        var result = await new LocalDiagnosticLog(directory).WriteAsync(kind);

        Assert.True(result.Written);
        Assert.StartsWith(prefix, result.Id);
        Assert.NotEmpty(result.Guidance);
        var line = Assert.Single(File.ReadLines(Path.Combine(directory, "studio.jsonl")));
        Assert.DoesNotContain("PrivateName", line);
        Assert.DoesNotContain("46.12345", line);
        using var record = JsonDocument.Parse(line);
        var entry = record.RootElement;
        Assert.Equal(new[] { "eventName", "guidance", "id", "severity", "timestampUtc" },
            entry.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(TimeSpan.Zero, entry.GetProperty("timestampUtc").GetDateTimeOffset().Offset);
        Assert.Equal("Error", entry.GetProperty("severity").GetString());
        Assert.Equal(kind.ToString(), entry.GetProperty("eventName").GetString());
        Assert.Equal(result.Id, entry.GetProperty("id").GetString());
        Assert.Equal(result.Guidance, entry.GetProperty("guidance").GetString());
    }

    [Fact]
    public async Task RotationRetainsNewestFiveFilesAcrossRestarts()
    {
        var unrelated = Path.Combine(_folder.FullName, "other.jsonl");
        File.WriteAllText(unrelated, "preserve");
        var ids = new string[7];
        for (int i = 0; i < ids.Length; i++)
        {
            var log = new LocalDiagnosticLog(_folder.FullName, maxFileBytes: 300);
            ids[i] = (await log.WriteAsync(DiagnosticEvent.ApplicationStarted)).Id;
        }

        Assert.Equal(5, _folder.GetFiles("studio*.jsonl").Length);
        for (int i = 0; i < 5; i++)
        {
            var name = i == 0 ? "studio.jsonl" : $"studio.{i}.jsonl";
            Assert.Contains(ids[^(i + 1)], File.ReadAllText(Path.Combine(_folder.FullName, name)));
        }
        Assert.Equal("preserve", File.ReadAllText(unrelated));
    }

    [Fact]
    public async Task ConcurrentRecordsRemainDistinctAndParseable()
    {
        var log = new LocalDiagnosticLog(_folder.FullName);
        var other = new LocalDiagnosticLog(_folder.FullName);
        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(i => (i % 2 == 0 ? log : other).WriteAsync(DiagnosticEvent.ExportFailed)));
        var ids = File.ReadLines(Path.Combine(_folder.FullName, "studio.jsonl"))
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line).GetProperty("id").GetString())
            .ToArray();

        Assert.Equal(results.Length, ids.Distinct().Count());
        Assert.All(results, result => Assert.Contains(result.Id, ids));
    }

    [Fact]
    public async Task StorageFailureStillReturnsActionableDiagnostic()
    {
        var blocked = Path.Combine(_folder.FullName, "file");
        File.WriteAllText(blocked, "preserve");
        var result = await new LocalDiagnosticLog(blocked).WriteAsync(DiagnosticEvent.ImportFailed);
        Assert.False(result.Written);
        Assert.StartsWith("VMS-IMPORT-", result.Id);
        Assert.NotEmpty(result.Guidance);
        Assert.Equal("preserve", File.ReadAllText(blocked));
    }

    [Fact]
    public async Task PreCancelledWriteCreatesNoFiles()
    {
        var log = new LocalDiagnosticLog(_folder.FullName);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            log.WriteAsync(DiagnosticEvent.ExportFailed, new CancellationToken(true)));
        Assert.Empty(_folder.GetFiles());
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
