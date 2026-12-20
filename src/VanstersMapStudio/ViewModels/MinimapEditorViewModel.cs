using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed partial class MapViewportViewModel
{
    internal ResourceLimits? OutputLimits { get; init; }
    internal string? ProjectFolder { get; init; }
    public ImmutableArray<Minimap> SavedMinimaps { get; private set => SetProperty(ref field, value); } = [];
    public Minimap? SelectedMinimap { get; set => SetProperty(ref field, value); }

    public MinimapEditorViewModel? OpenMinimap(bool create)
    {
        if (_lifetime.IsCancellationRequested || _scene == null || _bounds == null || _landmarkRoute == null) return null;
        Pause();
        Minimap? original = create ? null : SelectedMinimap;
        Minimap draft;
        if (create)
        {
            if (readOnly || !CanEditStroke) return null;
            if (SelectedLandmark == null && SelectedVisit == null)
            {
                LandmarkHint = "Select a saved landmark or choose a route visit first.";
                return null;
            }
            var size = project.Output.Preset.MinimapSize;
            draft = new(Guid.NewGuid(), SelectedLandmark?.Name ?? $"Minimap {project.Minimaps.Length + 1}",
                size.Width, size.Height, SelectedLandmark?.Id, SelectedVisit?.Candidate.Occurrence)
                { Layout = MinimapLayout.Default };
        }
        else if (original != null && project.Minimaps.Contains(original)) draft = original;
        else
        {
            LandmarkHint = "Select a minimap to open.";
            return null;
        }

        var snapshot = new MinimapSnapshot(project, draft, _scene, _bounds);
        return new(draft, snapshot, new(project.Output.Preset.IntroSize, project.Margins), !readOnly && CanEditStroke, renderer, _lifetime.Token, Apply,
            project.Output, OutputLimits ?? new ResourceLimits(new()), ProjectFolder);

        void Apply(Minimap edited)
        {
            if (_lifetime.IsCancellationRequested || readOnly || !CanEditStroke)
                throw new InvalidOperationException("Reopen the minimap in a writable project.");
            project.ApplyMinimap(edited, original, _landmarkRoute);
            SavedMinimaps = project.Minimaps;
            SelectedMinimap = edited;
        }
    }
}

public sealed class MinimapEditorViewModel : ObservableObject, IDisposable
{
    public const int PreviewLimit = 1440;
    private readonly Minimap _draft;
    private readonly CancellationTokenSource _lifetime;
    private readonly Action<Minimap> _apply;
    private readonly MinimapSnapshot _snapshot;
    private readonly IFrameRenderer _renderer;
    public string? Warning { get; private set => SetProperty(ref field, value); }

    private readonly ProjectOutput _output;
    private readonly ResourceLimits _limits;
    private readonly string? _folder;

    public OutputCheckViewModel CreateOutputCheck() =>
        new(_output, _limits, _folder, !CanEdit ? null : (_, size) =>
        {
            Width = size.Width.ToString(CultureInfo.CurrentCulture);
            Height = size.Height.ToString(CultureInfo.CurrentCulture);
        }, Width, Height);

    public OverlayPlacementViewModel Placement { get; }
    public string PreviewHelp => $"Progress ends at this visit. Choose Preview after edits. Previews fit within {PreviewLimit} px per side.";
    public bool CanEdit { get; }
    public string Anchor { get; }
    public string Name { get; set => Change(ref field, value); }
    public string Width { get; set => Change(ref field, value); }
    public string Height { get; set => Change(ref field, value); }
    public bool Local { get; set => Change(ref field, value); }
    public string Zoom { get; set => Change(ref field, value); }
    public string MarkerX { get; set => Change(ref field, value); }
    public string MarkerY { get; set => Change(ref field, value); }
    public string Opacity { get; set => Change(ref field, value); }
    public string Radius { get; set => Change(ref field, value); }
    public string Padding { get; set => Change(ref field, value); }
    public MinimapLabels[] Densities { get; } = Enum.GetValues<MinimapLabels>();
    public MinimapLabels Density { get; set => Change(ref field, value); }
    public string? Error { get; private set => SetProperty(ref field, value); }
    public BitmapSource? Preview { get; private set => SetProperty(ref field, value); }
    public bool Ready { get; private set => SetProperty(ref field, value); } = true;
    private int _revision;
    private bool _disposed;

    internal MinimapEditorViewModel(Minimap draft, MinimapSnapshot snapshot, OverlayPlacementViewModel placement, bool canEdit,
        IFrameRenderer renderer, CancellationToken token, Action<Minimap> apply,
        ProjectOutput output, ResourceLimits limits, string? folder)
    {
        _output = output;
        _limits = limits;
        _folder = folder;
        Placement = placement;
        _draft = draft;
        _apply = apply;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        CanEdit = canEdit;
        Name = draft.Name;
        Width = draft.Width.ToString(CultureInfo.CurrentCulture);
        Height = draft.Height.ToString(CultureInfo.CurrentCulture);
        Local = draft.Camera.Local;
        Zoom = draft.Camera.Zoom.ToString(CultureInfo.CurrentCulture);
        MarkerX = draft.Camera.XPercent.ToString(CultureInfo.CurrentCulture);
        MarkerY = draft.Camera.YPercent.ToString(CultureInfo.CurrentCulture);
        Opacity = draft.Layout.OpacityPercent.ToString(CultureInfo.CurrentCulture);
        Radius = draft.Layout.CornerRadius.ToString(CultureInfo.CurrentCulture);
        Padding = draft.Layout.Padding.ToString(CultureInfo.CurrentCulture);
        Density = draft.Layout.Labels;
        _snapshot = snapshot;
        _renderer = renderer;
        var visit = snapshot.Visit;
        Anchor = $"{snapshot.Landmark?.Name ?? "Route visit"} · Segment {visit.SegmentIndex + 1} · {visit.DistanceMetres:F2} m";
    }

    private (BitmapSource Image, string? Warning) Render(Minimap settings, CancellationToken token)
    {
        double factor = Math.Min(1, (double)PreviewLimit / Math.Max(settings.Width, settings.Height));
        var size = new FrameSize(Math.Max(1, (int)Math.Round(settings.Width * factor)),
            Math.Max(1, (int)Math.Round(settings.Height * factor)));
        var layout = settings.Layout;
        if (factor < 1)
            layout = layout with
            {
                CornerRadius = (int)Math.Floor(layout.CornerRadius * factor),
                Padding = (int)Math.Floor(layout.Padding * factor)
            };
        var frame = _snapshot.EvaluatePreview(settings.Name, size, token, settings.Camera, layout);
        var image = PreviewBitmap.Render(_renderer, frame.Scene, frame.Camera, size, frame.State, out var fonts, token);
        return (image, MapViewportViewModel.DescribeLabels(null, fonts, _snapshot.TitleArea(size, layout)));
    }

    private void Change<T>(ref T fieldValue, T value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (!SetProperty(ref fieldValue, value, property)) return;
        if (property is nameof(Width) or nameof(Height)) Placement.SetSize(Width, Height);
        _revision++;
        Preview = null;
        Warning = null;
        Error = null;
    }

    private Minimap Build()
    {
        if (!int.TryParse(Width, out int width) || !int.TryParse(Height, out int height))
            throw new ArgumentException("Enter whole pixel dimensions.");
        var camera = Local
            ? new MinimapCamera { Local = true, Zoom = Number(Zoom), XPercent = Number(MarkerX), YPercent = Number(MarkerY) }
            : _draft.Camera with { Local = false };
        if (!int.TryParse(Opacity, out int opacity) || !int.TryParse(Radius, out int radius) ||
            !int.TryParse(Padding, out int padding))
            throw new ArgumentException("Enter whole numbers for opacity, corner radius and padding.");
        var layout = new MinimapLayout { OpacityPercent = opacity, CornerRadius = radius, Padding = padding, Labels = Density };
        var map = _draft with { Name = Name.Trim(), Width = width, Height = height, Camera = camera, Layout = layout };
        map.ValidateSettings();
        _snapshot.CameraFor(map.Size, camera, layout);
        return map;

        static double Number(string input) =>
            double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) && double.IsFinite(value)
                ? value : throw new ArgumentException("Enter numbers for zoom and both marker positions.");
    }

    public async Task PreviewAsync()
    {
        if (!Ready || _lifetime.IsCancellationRequested) return;
        var token = _lifetime.Token;
        int revision = _revision;
        Ready = false;
        Preview = null;
        Warning = null;
        Error = null;
        try
        {
            var settings = Build();
            var result = await Task.Run(() => Render(settings, token), token);
            if (!token.IsCancellationRequested && revision == _revision)
            {
                Preview = result.Image;
                Warning = result.Warning;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or COMException
            or OverflowException or OutOfMemoryException or NotSupportedException)
        {
            if (!token.IsCancellationRequested && revision == _revision)
                Error = error is ArgumentException or AttributionException ? error.Message :
                    "Could not draw the minimap. Check its dimensions and map layers.";
        }
        finally { Ready = true; }
    }

    public bool Apply()
    {
        if (!CanEdit || _lifetime.IsCancellationRequested) return false;
        try
        {
            _apply(Build());
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            Error = error.Message;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        Preview = null;
    }
}
