using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class VisitReview(AffectedVisit item) : ObservableObject
{
    public AffectedVisit Item => item;
    public VisitDecision Decision { get; private set; } = new(item, null, false);
    public string Description => $"{(item.Landmark == null ? "Minimap" : "Landmark")} · {item.Name} · " +
        $"segment {item.Previous.SegmentIndex + 1}, {item.Previous.DistanceMetres:F2} m" +
        (item.Landmark == null || item.Maps.IsEmpty ? "" :
            "\nLinked minimaps: " + string.Join(", ", item.Maps.Select(map => map.Name)));
    public string Status { get; private set => SetProperty(ref field, value); } = "Unresolved";

    internal void Choose(VisitChoice? visit, bool remove)
    {
        Decision = new(item, visit?.Candidate.Occurrence, remove);
        Status = remove ? "Remove this item and its linked minimaps" :
            visit == null ? "Unresolved" : $"Reassign to {visit.Description}";
    }
}

public sealed class RecordingReplacementViewModel : ObservableObject, IDisposable
{
    private readonly RecordingReplacement _review;
    private readonly CancellationTokenSource _lifetime;
    public ImmutableArray<VisitReview> Items { get; }
    public string Summary => $"New recording · {_review.SampleCount:N0} points · {_review.SegmentCount:N0} segments · {_review.TotalMetres:G} m";
    public VisitReview? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            Distance = "";
            ClearSearch();
        }
    }
    public string Distance { get; set { if (SetProperty(ref field, value)) ClearSearch(); } } = "";
    public ImmutableArray<VisitChoice> Visits { get; private set => SetProperty(ref field, value); } = [];
    public VisitChoice? Choice { get; set => SetProperty(ref field, value); }
    public string? Message { get; private set => SetProperty(ref field, value); }
    public bool Ready
    {
        get;
        private set
        {
            if (SetProperty(ref field, value)) UpdateConfirmation();
        }
    } = true;
    public bool CanConfirm { get; private set => SetProperty(ref field, value); }
    public ImmutableArray<VisitDecision> Decisions => [.. Items.Select(row => row.Decision)];

    public RecordingReplacementViewModel(RecordingReplacement review, CancellationToken token)
    {
        _review = review;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Items = [.. review.Items.Select(item => new VisitReview(item))];
        Selected = Items.FirstOrDefault();
        CanConfirm = Items.IsEmpty;
        if (CanConfirm) Message = "No landmarks or minimaps are attached to this recording.";
    }

    private void ClearSearch()
    {
        Choice = null;
        Visits = [];
        Message = null;
    }

    public async Task FindAsync()
    {
        if (!Ready || Selected is not { } row) return;
        ClearSearch();
        var input = Distance;
        var token = _lifetime.Token;
        Ready = false;
        try
        {
            double? metres = null;
            if (!string.IsNullOrWhiteSpace(input))
            {
                if (!double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out double number))
                    throw new ArgumentException("Enter a distance in metres or leave it blank.");
                metres = number;
            }
            var found = await Task.Run(() => _review.Find(row.Item, metres, token), token);
            if (token.IsCancellationRequested || row != Selected || input != Distance) return;
            Visits = [.. found.Select(candidate => new VisitChoice(candidate))];
            Message = Visits.IsEmpty ? "No matching visit. Try a distance from the new start." :
                "Select a visit and choose Reassign. Check the segment and distance.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or InvalidDataException)
        {
            if (!token.IsCancellationRequested) Message = error.Message;
        }
        finally { Ready = true; }
    }

    public void Assign()
    {
        if (Choice == null || !Visits.Contains(Choice))
        {
            Message = "Select a visit in the new recording first.";
            return;
        }
        Resolve(Choice, false);
    }

    public void Remove() => Resolve(null, true);
    public void Reset() => Resolve(null, false);

    private void Resolve(VisitChoice? choice, bool remove)
    {
        if (Selected == null || !Ready) return;
        Selected.Choose(choice, remove);
        ClearSearch();
        UpdateConfirmation();
    }

    private void UpdateConfirmation() =>
        CanConfirm = Ready && Items.All(row => row.Decision.Remove || row.Decision.Assignment != null);

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
