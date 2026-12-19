using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

// Versions stay unique when a new edit replaces a redo branch or evicts an old entry.
public sealed class EditHistory<T>(T initial) where T : notnull
{
    public const int Capacity = 100;
    private readonly List<(long Version, T Value)> _entries = [(0, initial)];
    private int _index;
    private long _next;
    public long Version => _entries[_index].Version;
    public T Current => _entries[_index].Value;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index + 1 < _entries.Count;

    public void DiscardRedo() => _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);

    public void Record(T value, bool continueGesture = false)
    {
        if (EqualityComparer<T>.Default.Equals(Current, value)) return;
        DiscardRedo();
        if (continueGesture && CanUndo)
        {
            _entries[_index] = (++_next, value);
            return;
        }
        _entries.Add((++_next, value));
        if (_index == Capacity) _entries.RemoveAt(0);
        else _index++;
    }

    public T Undo() => CanUndo ? _entries[--_index].Value : Current;
    public T Redo() => CanRedo ? _entries[++_index].Value : Current;
}

public sealed partial class AdventureProject
{
    // Share immutable edit values only. Recordings, native images, managed files
    // and commercial approvals have independent lifetimes outside edit history.
    private sealed record EditState(MapTheme Defaults, ThemeOverrides Overrides, MapLabels Labels,
        SafeMargins Margins, LayerSettings Layers, ImmutableArray<Landmark> Landmarks, ImmutableArray<Minimap> Minimaps,
        Guid? Icon, ReferencePreviewPermission? Permission, ProjectOutput Output,
        RouteProcessingSettings Processing);

    private EditState CaptureEdits() => new(Theme.Defaults, Theme.Overrides, Labels, Margins, Layers,
        Landmarks, Minimaps, IconAssetId, ReferencePermission, Output, Processing);

    public sealed class History(AdventureProject project)
    {
        private readonly EditHistory<EditState> _edits = new(project.CaptureEdits());
        // Managed asset registration may invalidate redo on a worker thread.
        public long Version { get { lock (_edits) return _edits.Version; } }
        public bool CanUndo { get { lock (_edits) return _edits.CanUndo; } }
        public bool CanRedo { get { lock (_edits) return _edits.CanRedo; } }
        public bool Restoring { get; private set; }
        private bool _draggingLayer;
        private long? _lastLayerChange;

        public void SetLayerDrag(bool active)
        {
            lock (_edits)
            {
                _draggingLayer = active;
                _lastLayerChange = null;
            }
        }

        public void Record()
        {
            lock (_edits)
            {
                if (Restoring) return;
                var next = project.CaptureEdits();
                bool dragging = _draggingLayer && next.Layers != _edits.Current.Layers;
                _edits.Record(next, dragging && _lastLayerChange == _edits.Version);
                _lastLayerChange = dragging ? _edits.Version : null;
            }
        }

        public void DiscardRedo()
        {
            lock (_edits)
            {
                _lastLayerChange = null;
                _edits.DiscardRedo();
            }
        }

        public void Move(bool redo)
        {
            EditState target;
            lock (_edits)
            {
                if (Restoring || !(redo ? _edits.CanRedo : _edits.CanUndo)) return;
                Restoring = true;
                _lastLayerChange = null;
                target = redo ? _edits.Redo() : _edits.Undo();
            }
            try { project.RestoreEdits(target); }
            finally { Restoring = false; }
        }
    }

    private void RestoreEdits(EditState state)
    {
        var before = CaptureEdits();
        Labels = state.Labels;
        Margins = state.Margins;
        Landmarks = state.Landmarks;
        Minimaps = state.Minimaps;
        IconAssetId = state.Icon;
        Output = state.Output;
        Processing = state.Processing;
        ReferencePermission = state.Permission == ReferenceTerms ? state.Permission : null;
        Layers = ReferenceAssetId.HasValue && ReferencePermission == null && state.Layers.ReferenceRoute.Visible
            ? state.Layers with { ReferenceRoute = new(false, state.Layers.ReferenceRoute.OpacityPercent) }
            : state.Layers;
        Theme.Apply(state.Defaults, state.Overrides);
        if (Labels != before.Labels) LabelsChanged?.Invoke(this, EventArgs.Empty);
        if (Margins != before.Margins) MarginsChanged?.Invoke(this, EventArgs.Empty);
        if (Landmarks != before.Landmarks) LandmarksChanged?.Invoke(this, EventArgs.Empty);
        if (Minimaps != before.Minimaps) MinimapsChanged?.Invoke(this, EventArgs.Empty);
        if (IconAssetId != before.Icon) IconChanged?.Invoke(this, EventArgs.Empty);
        if (Output != before.Output) IntroChanged?.Invoke(this, EventArgs.Empty);
        if (Processing != before.Processing) ProcessingChanged?.Invoke(this, EventArgs.Empty);
        if (Layers != before.Layers) LayersChanged?.Invoke(this, EventArgs.Empty);
    }

    // An Apply in the labels dialog is one edit, including fonts and safe areas.
    public void ApplyLabelStyle(MapLabels labels, SafeMargins margins, ThemeOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(margins);
        labels.Validate(Grid == null ? null : new Geography.ProjectProjection(Grid));
        _ = new ProjectTheme(Theme.Defaults, overrides);
        bool labelsChanged = Labels != labels;
        bool marginsChanged = Margins != margins;
        Labels = labels;
        Margins = margins;
        Theme.SetOverrides(overrides);
        if (labelsChanged) LabelsChanged?.Invoke(this, EventArgs.Empty);
        if (marginsChanged) MarginsChanged?.Invoke(this, EventArgs.Empty);
    }
}
