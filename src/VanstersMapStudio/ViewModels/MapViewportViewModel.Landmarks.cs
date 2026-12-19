using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.ViewModels;

public sealed record LandmarkDeletion(Landmark Landmark, ImmutableArray<Minimap> Linked)
{
    public string Visit => $"Segment {Landmark.Occurrence.SegmentIndex + 1} · {Landmark.Occurrence.DistanceMetres:F2} m";
    public string Impact => Linked.Length switch
    {
        0 => "No minimaps are linked to this landmark.",
        1 => "This linked minimap will also be deleted.",
        _ => $"These {Linked.Length} linked minimaps will also be deleted."
    };
    public string Action => Linked.IsEmpty ? "Delete landmark" : "Delete all listed items";
}

public sealed record VisitChoice(LandmarkCandidate Candidate)
{
    public string Description
    {
        get
        {
            var o = Candidate.Occurrence;
            string time = Candidate.TimeUtc?.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)
                ?? "Time unavailable";
            return $"Segment {o.SegmentIndex + 1} · {o.DistanceMetres:F2} m\nSamples {o.StartIndex + 1}–{o.StartIndex + 2}\n{time}";
        }
    }
    public override string ToString() => Description;
}

public sealed partial class MapViewportViewModel
{
    private const double CoordinateRadiusMetres = 10;
    private const double ClickRadiusPixels = 10;
    private LandmarkRoute? _landmarkRoute;
    private Landmark? _highlight;
    private CancellationTokenSource? _search;
    private VisitChoice? _visit;
    private Landmark? _saved;
    public string LandmarkName { get; set => SetProperty(ref field, value); } = "";
    public string LongitudeInput { get; set; } = "";
    public string LatitudeInput { get; set; } = "";
    public string DistanceInput { get; set; } = "";
    public string LandmarkHint { get; private set => SetProperty(ref field, value); } = "";
    public ImmutableArray<VisitChoice> Visits { get; private set => SetProperty(ref field, value); } = [];
    public ImmutableArray<Landmark> SavedLandmarks { get; private set => SetProperty(ref field, value); } = [];

    public VisitChoice? SelectedVisit
    {
        get => _visit;
        set
        {
            if (value == null || !Visits.Contains(value) || !SetProperty(ref _visit, value)) return;
            SetProperty(ref _saved, null, nameof(SelectedLandmark));
            ShowOccurrence(new Landmark(Guid.Empty, "Selected visit", value.Candidate.Occurrence));
        }
    }

    public Landmark? SelectedLandmark
    {
        get => _saved;
        set
        {
            if (_scene == null || value == null || !SavedLandmarks.Contains(value) || !SetProperty(ref _saved, value)) return;
            _search?.Cancel();
            SetProperty(ref _visit, null, nameof(SelectedVisit));
            ShowOccurrence(value);
        }
    }

    private void RestoreHighlight()
    {
        SetProperty(ref _saved, SavedLandmarks[^1], nameof(SelectedLandmark));
        Highlight(SavedLandmarks[^1]);
    }

    private void Highlight(Landmark item)
    {
        _highlight = item;
        var o = item.Occurrence;
        _manualPercent = 100 * (o.DistanceMetres / _scene!.TotalMetres);
        if (!ShowIntroCamera) DisplayProgress(_manualPercent);
        LandmarkHint = $"{item.Name} · segment {o.SegmentIndex + 1} · {o.DistanceMetres:F2} m\n" +
            $"{o.Location.Longitude:F7}, {o.Location.Latitude:F7}";
    }

    private void ShowOccurrence(Landmark item)
    {
        LeaveCameraPreview();
        Highlight(item);
        if (_bounds != null && Size != default)
        {
            var point = _bounds.Projection.Project(item.Occurrence.Location);
            var pixel = new FrameTransform(Camera, Size).WorldToScreen(point);
            const int inset = 24;
            if (pixel.X < inset || pixel.X > Size.Width - inset || pixel.Y < inset || pixel.Y > Size.Height - inset)
            {
                Camera = new(point, Camera.MetresPerPixel);
                _fitted = false;
                _views.Record(new(Camera, false));
            }
            _ = RefreshAsync();
        }
    }

    private void ClearHighlight()
    {
        _highlight = null;
        SetProperty(ref _visit, null, nameof(SelectedVisit));
        SetProperty(ref _saved, null, nameof(SelectedLandmark));
        LandmarkHint = "";
    }

    public Task FindAtPixelAsync(PixelPoint pixel)
    {
        if (Size == default || _scene == null) return Task.CompletedTask;
        var point = new FrameTransform(Camera, Size).ScreenToWorld(pixel);
        double radius = ClickRadiusPixels * Camera.MetresPerPixel;
        return SearchAsync((route, token) => route.Near(point, radius, token));
    }

    private static double Number(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double number) || !double.IsFinite(number))
            throw new ArgumentException("Enter a finite number in each required field.");
        return number;
    }

    public Task FindCoordinatesAsync()
    {
        var projection = _bounds?.Projection;
        string longitude = LongitudeInput, latitude = LatitudeInput;
        return SearchAsync((route, token) => route.Near(projection!.Project(new(Number(longitude), Number(latitude))),
            CoordinateRadiusMetres, token));
    }

    public Task FindDistanceAsync()
    {
        string input = DistanceInput;
        return SearchAsync((route, token) => route.AtDistance(Number(input), token));
    }

    private async Task SearchAsync(Func<LandmarkRoute, CancellationToken, ImmutableArray<LandmarkCandidate>> find)
    {
        if (_landmarkRoute is not { } route || _lifetime.IsCancellationRequested) return;
        _search?.Cancel();
        using var search = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _search = search;
        LeaveCameraPreview();
        ClearHighlight();
        Visits = [];
        LandmarkHint = "Finding visits…";
        _ = RefreshAsync();
        try
        {
            var result = await Task.Run(() => find(route, search.Token), search.Token);
            if (search.IsCancellationRequested) return;
            Visits = [.. result.Select(candidate => new VisitChoice(candidate))];
            if (Visits.Length == 1) SelectedVisit = Visits[0];
            else LandmarkHint = Visits.IsEmpty ? "No route nearby. Select a recorded stroke." :
                $"Choose one of {Visits.Length} visits.";
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or InvalidDataException)
        {
            if (!search.IsCancellationRequested) LandmarkHint = error.Message;
        }
        finally { if (_search == search) _search = null; }
    }

    public LandmarkEditorViewModel? CreateLandmarkEditor() =>
        CanEditStroke && !readOnly && !_lifetime.IsCancellationRequested && SelectedLandmark is { } item
            ? new(item, ProjectTheme.Current.Landmark) : null;

    public bool ApplyLandmark(LandmarkEditorViewModel draft)
    {
        if (readOnly || !CanEditStroke || _lifetime.IsCancellationRequested || draft.Original != SelectedLandmark)
        {
            draft.Error = "Select the saved landmark again in a writable project.";
            return false;
        }
        try
        {
            var updated = project.EditLandmark(draft.Original, draft.Label, draft.Build());
            draft.Error = null;
            if (updated == draft.Original) return true;
            SavedLandmarks = project.Landmarks;
            SetProperty(ref _saved, updated, nameof(SelectedLandmark));
            Highlight(updated);
            if (Size != default) _ = RefreshAsync();
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            draft.Error = error.Message;
            return false;
        }
    }

    public bool DeleteLandmark(Func<LandmarkDeletion, bool> confirm)
    {
        if (readOnly || !CanEditStroke || _lifetime.IsCancellationRequested || SelectedLandmark is not { } item)
            return false;
        Pause();
        bool cancelled = false;
        bool deleted = project.TryDeleteLandmark(item, linked =>
        {
            cancelled = !confirm(new(item, linked));
            return !cancelled && !_lifetime.IsCancellationRequested && CanEditStroke && SelectedLandmark == item;
        });
        if (!deleted)
        {
            if (!cancelled && !_lifetime.IsCancellationRequested)
                LandmarkHint = "Selection or project changed. Reopen the map to review the landmark again.";
            return false;
        }

        ClearHighlight();
        SavedLandmarks = project.Landmarks;
        if (SavedMinimaps != project.Minimaps)
        {
            var previous = SelectedMinimap;
            SavedMinimaps = project.Minimaps;
            SelectedMinimap = previous?.LandmarkId == item.Id ? null : previous;
        }
        LandmarkHint = "Landmark deleted. Close the map and choose Edit → Undo project edit to restore it.";
        if (Size != default) _ = RefreshAsync();
        return true;
    }

    public void CreateLandmark()
    {
        if (readOnly || !CanEditStroke || _landmarkRoute == null || _lifetime.IsCancellationRequested) return;
        if (SelectedVisit == null) { LandmarkHint = "Choose a visit first."; return; }
        if (string.IsNullOrWhiteSpace(LandmarkName) || LandmarkName.Length > MapLabels.MaxPlaceLength || LandmarkName.Contains('\0'))
        {
            LandmarkHint = $"Enter a name up to {MapLabels.MaxPlaceLength} characters.";
            return;
        }
        var item = project.AddLandmark(LandmarkName, SelectedVisit.Candidate.Occurrence, _landmarkRoute);
        SavedLandmarks = project.Landmarks;
        SelectedLandmark = item;
        LandmarkName = "";
        Visits = [];
    }
}
