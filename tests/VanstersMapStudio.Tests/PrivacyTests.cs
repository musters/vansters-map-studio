using System;
using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.IO;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

// Network events are process-wide. Keep unrelated tests out of the capture.
[CollectionDefinition("Offline workflow", DisableParallelization = true)]
public sealed class OfflineCollection { }

[Collection("Offline workflow")]
public sealed class PrivacyTests
{
    private sealed class NetworkMonitor : EventListener
    {
        public ConcurrentQueue<string> Attempts { get; } = new();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name is "System.Net.Http" or "System.Net.Sockets" or
                "System.Net.NameResolution" or "System.Net.Security")
                EnableEvents(source, EventLevel.Informational);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (data.EventName is "RequestStart" or "ConnectStart" or "ResolutionStart" or "HandshakeStart")
                Attempts?.Enqueue(data.EventSource.Name + "." + data.EventName);
        }
    }

    [Fact]
    public async Task LocalRecordingAndReferenceExportOnlyPublicCreditsWithoutNetworkRequests()
    {
        var folder = Directory.CreateTempSubdirectory("Private trip ");
        string At(string name) => Path.Combine(folder.FullName, name);
        const string url = "https://example.invalid/maps?edition=test";
        using var network = new NetworkMonitor();
        try
        {
            using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(new() { Name = "SecretTrip", Title = "Private Lake", Region = "Hidden North" }, () => true));
            string file = At("SecretTrip.vmsproj");
            Assert.True(await shell.SaveProjectAsync(file), shell.SaveStatus);
            File.WriteAllText(At("private.gpx"), """
                <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
                  <trk><trkseg>
                    <trkpt lon="-75.1234567" lat="46.2345678"><time>2026-06-05T12:34:56Z</time></trkpt>
                    <trkpt lon="-75.1198765" lat="46.2356789"><time>2026-06-05T12:35:56Z</time></trkpt>
                  </trkseg></trk>
                </gpx>
                """);
            Assert.True(await shell.ImportRecordingAsync(At("private.gpx")), shell.SaveStatus);
            File.WriteAllText(At("reference.gpx"), """
                <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
                  <rte><rtept lon="-75.1223456" lat="46.2349876"/><rtept lon="-75.1201234" lat="46.2351234"/></rte>
                </gpx>
                """);
            var reference = new MapImportViewModel(At("reference.gpx"), null, reference: true)
            {
                Approved = true, Provider = "Synthetic", Version = "1", Licence = "Test licence",
                Credit = "Trail credit", Permitted = "Local display", Url = url
            };
            Assert.True(await shell.TryImportMapAsync(reference, default), reference.Error);
            shell.ToggleReference(_ => true);
            Assert.True(await shell.SaveProjectAsync(file), shell.SaveStatus);
            Assert.Contains("75.1234567", File.ReadAllText(file));
            Assert.True(await shell.OpenProjectAsync(file, () => true), shell.SaveStatus);
            using var viewport = shell.CreateViewport();
            await viewport.ResizeAsync(new(640, 360));
            await viewport.LoadAsync();
            Assert.NotNull(viewport.Image);

            string output = At("Intro.png");
            var model = shell.CreateExport();
            var prompts = new ExportPrompts(_ => ReviewDecision.ConfirmCommercialVideoRights, _ => true,
                (_, _) => throw new InvalidOperationException());
            Assert.True(await model.ExportAsync(output, prompts), model.Status);
            Assert.Contains(url, File.ReadAllText(output + ".credits.txt"));
            Assert.Contains("Trail credit", File.ReadAllText(output + ".credits.json"));
            foreach (string suffix in new[] { ".manifest.json", ".credits.json", ".credits.txt" })
            {
                string metadata = File.ReadAllText(output + suffix);
                foreach (string value in new[] { "75.123456", "46.234567", "75.122345", "46.234987",
                    "12:34:56", "SecretTrip", "Private Lake", "private.gpx", "reference.gpx", folder.Name })
                    Assert.DoesNotContain(value, metadata);
            }
        }
        finally { folder.Delete(true); }
        Assert.Empty(network.Attempts);
    }
}
