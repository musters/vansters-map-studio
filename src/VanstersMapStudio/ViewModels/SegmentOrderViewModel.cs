using System;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.ViewModels;

public sealed class SegmentOrderViewModel(RecordedGpx recording, Func<ImmutableArray<int>, CancellationToken, Task> apply) : Mvvm.ObservableObject
{
    public readonly record struct Row(int Index, int Source, RecordedSegment Segment)
    {
        public override string ToString()
        {
            static string Point(RecordedSample sample) =>
                FormattableString.Invariant($"({sample.Position.Latitude:F6}, {sample.Position.Longitude:F6})");
            var points = Segment.Samples;
            string ends = points.Length switch
            {
                0 => "Empty",
                1 => Point(points[0]),
                _ => $"{Point(points[0])} → {Point(points[^1])}"
            };
            return $"Source {Source + 1} · Track {Segment.TrackIndex + 1} · {points.Length:N0} points   {ends}";
        }
    }

    public ObservableCollection<Row> Rows { get; private set => SetProperty(ref field, value); } = new(recording.Segments.Select((segment, i) =>
        new Row(i, recording.SourceOrder.IsEmpty ? i : recording.SourceOrder[i], segment)));

    public int Move(int selected, int delta)
    {
        int next = selected + delta;
        if (selected < 0 || selected >= Rows.Count || next < 0 || next >= Rows.Count) return selected;
        Rows.Move(selected, next);
        return next;
    }

    public int Restore(int selected)
    {
        int source = selected < 0 ? 0 : Rows[selected].Source;
        var rows = new Row[Rows.Count];
        foreach (var row in Rows) rows[row.Source] = row;
        Rows = new(rows);
        return source;
    }

    public Task ApplyAsync(CancellationToken token) =>
        Rows.Where((row, index) => row.Index != index).Any()
            ? apply(Rows.Select(row => row.Index).ToImmutableArray(), token)
            : Task.CompletedTask;
}
