using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class ProjectFontReview : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private string? _warning;
    private string _details = "Checking installed fonts…";
    public string? Warning { get => _warning; private set => SetProperty(ref _warning, value); }
    public string Details { get => _details; private set => SetProperty(ref _details, value); }
    public Task Completion { get; }
    internal ThemeFont Title { get; }
    internal ThemeFont Label { get; }
    internal MapLabels Labels { get; }

    internal ProjectFontReview(IFrameRenderer renderer, AdventureProject project)
    {
        var theme = project.Theme.Current;
        Title = theme.TitleFont;
        Label = theme.LabelFont;
        Labels = project.Labels;
        Completion = CheckAsync(renderer, Labels.Title, Labels.Region, _lifetime.Token);
    }

    private async Task CheckAsync(IFrameRenderer renderer, string title, string region, CancellationToken token)
    {
        var warnings = new List<string>();
        var details = new List<string>();
        var faces = new HashSet<FontIdentity>();
        try
        {
            await Task.Run(() =>
            {
                Inspect("Title", title, Title);
                Inspect("Region", region, Label);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        if (token.IsCancellationRequested) return;
        foreach (var face in faces)
            details.Add($"{face.Family} {face.Face} • {face.Version ?? "Version unknown"}\n" +
                face.UsageRights + (face.LicenceDescription == null ? "" : $"\n{face.LicenceDescription}"));
        Details = string.Join("\n\n", details);
        Warning = warnings.Count == 0 ? null : string.Join("\n", warnings);

        void Inspect(string role, string text, ThemeFont font)
        {
            try
            {
                var result = renderer.Measure(text, font, token);
                string used = string.Join(", ", result.Resolved.Select(f => f.Family));
                string order = string.Join(" → ", font.SearchOrder);
                details.Add($"{role} • {font.SizePixels} px\nSearch order  {order}\nUsing  {used}");
                faces.UnionWith(result.Resolved);
                if (result.MissingFamily)
                    warnings.Add($"{role} font “{font.Family}” is unavailable. Using {used}. Install the requested font and restart the app.");
                if (result.GlyphFallback)
                    warnings.Add($"{role} needs a substitute for some characters. Using {used}. Check the layout.");
                if (!result.UnsupportedCodePoints.IsEmpty)
                {
                    const int maxExamples = 6;
                    string codes = string.Join(", ", result.UnsupportedCodePoints.Take(maxExamples).Select(c => $"U+{c:X4}"));
                    if (result.UnsupportedCodePoints.Length > maxExamples) codes += "…";
                    warnings.Add($"{role} has unsupported characters ({codes}). Check the text or use a font that covers them.");
                }
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException
                or NotSupportedException or OverflowException)
            {
                warnings.Add($"Could not check the {role.ToLowerInvariant()} font “{font.Family}”. Check the installed fonts and text length.");
            }
        }
    }

    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested) return;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
