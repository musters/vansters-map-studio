using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.ViewModels;

public sealed partial class MapViewportViewModel
{
    private MapLabelLayout? _layout;
    private bool _checkingLabels;
    private string? _labelWarning;
    public string? LabelWarning { get => _labelWarning; private set => SetProperty(ref _labelWarning, value); }

    private bool _showGuides;
    public bool ShowGuides { get => _showGuides; set => SetProperty(ref _showGuides, value); }
    private SafeMargins _margins = project.Margins;
    public SafeMargins Margins { get => _margins; private set => SetProperty(ref _margins, value); }

    public MapLabelsViewModel CreateLabelEditor() => new(project.Labels, ProjectTheme.Current, Margins);

    public async Task<bool> ApplyLabelsAsync(MapLabelsViewModel editor, CancellationToken cancellationToken = default)
    {
        if (!CanEditStroke || _bounds == null || Size == default || _lifetime.IsCancellationRequested) return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        var token = linked.Token;
        CanEditStroke = false;
        editor.Error = null;
        try
        {
            var projection = _bounds.Projection;
            var (labels, overrides, margins) = editor.Build(ProjectTheme, projection);
            var proposed = new ProjectTheme(ProjectTheme.Defaults, overrides).Current;
            var layout = await Task.Run(() => MapLabelLayout.Prepare(labels, proposed, projection, renderer, token), token);
            // Finish any pending navigation and draw the candidate before committing
            // either the theme or the display text. Closing the dialog cancels both.
            _checkingLabels = true;
            await _rendering.WaitAsync(token);
            var view = (Camera, Size, ProgressPercent, PreviewFrame);
            var candidate = await RenderAsync(layout, proposed, margins, token);
            token.ThrowIfCancellationRequested();
            if (view != (Camera, Size, ProgressPercent, PreviewFrame))
            {
                editor.Error = "The view changed while checking labels. Apply again to use the new view.";
                return false;
            }
            ProjectTheme.SetOverrides(overrides);
            project.SetLabels(labels);
            project.SetMargins(margins);
            Margins = margins;
            _layout = layout;
            _scene = candidate.Scene;
            Publish(candidate.Image, candidate.Warning);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error) when (IsLabelFailure(error))
        {
            editor.Error = error is ArgumentException or AttributionException ? error.Message :
                "Could not draw the labels. Check the installed font families and sizes.";
            return false;
        }
        finally
        {
            _checkingLabels = false;
            CanEditStroke = !_lifetime.IsCancellationRequested;
            if (_pending) _ = RefreshAsync();
        }
    }

    private static bool IsLabelFailure(Exception error) => error is ArgumentException or COMException
        or InvalidOperationException or OverflowException or NotSupportedException or OutOfMemoryException;

    private static string? DescribeLabels(MapLabelLayout layout, FontManifest fonts, PixelBounds titleArea)
    {
        var warnings = new List<string>();
        var credit = fonts.Labels.LastOrDefault(item => item.IsAttribution)?.InkBounds;
        for (int i = 0; i < fonts.Labels.Length; i++)
        {
            var label = fonts.Labels[i];
            string role = label.IsAttribution ? "Attribution" : layout.Role(i);
            if (!label.IsAttribution && credit is { } area && label.InkBounds is { } ink &&
                ink.Left < area.Right && ink.Right > area.Left && ink.Top < area.Bottom && ink.Bottom > area.Top)
                warnings.Add($"{role} overlaps attribution. Enlarge the view or adjust the label.");
            if (label.MissingFamily || label.GlyphFallback)
                warnings.Add($"{role} uses {string.Join(", ", label.Resolved.Select(f => f.Family))} as a substitute.");
            if (!label.UnsupportedCodePoints.IsEmpty)
                warnings.Add($"{role} has unsupported characters including U+{label.UnsupportedCodePoints[0]:X4}.");
            if (label.MayClip)
                warnings.Add($"{role} may extend outside the frame. Adjust the text, size or view.");
            else if (label.InkBounds is { } bounds && !titleArea.Contains(bounds))
                warnings.Add($"{role} extends outside the title-safe area. Adjust the text, view or margins.");
        }
        return warnings.Count == 0 ? null : string.Join("\n", warnings);
    }
}
