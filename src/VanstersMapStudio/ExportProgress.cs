using System;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio;

public enum ExportStage { Waiting, Checking, Preparing, Rendering, Finishing, Finished, Stopped, Canceled, Failed }

public sealed record ExportReading(ExportStage Stage, int Rendered, int Total, TimeSpan Elapsed, TimeSpan? Remaining)
{
    public bool CancelRequested { get; init; }
    public bool IsBusy => Stage != ExportStage.Waiting && !Ended;
    public bool CanCancel => IsBusy && !CancelRequested;
    public bool Ended => Stage is ExportStage.Finished or ExportStage.Stopped or ExportStage.Canceled or ExportStage.Failed;
}

// Single job, one producer and any number of readers. Never call UI code under the lock.
public sealed class ExportProgress(TimeProvider? time = null)
{
    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private ExportStage _stage;
    private int _rendered, _total;
    private long _start, _renderStart;
    private long? _end;
    private CancellationTokenSource? _active;
    private bool _closing;
    private Task _callbacks = Task.CompletedTask;

    public void RequestCancel()
    {
        lock (_gate)
        {
            // CancelAsync marks the token immediately and runs process shutdown off the dispatcher.
            if (!_closing && _active is { IsCancellationRequested: false } active)
                _callbacks = active.CancelAsync();
        }
    }

    public ExportReading Read()
    {
        lock (_gate)
        {
            long now = _end ?? _clock.GetTimestamp();
            var elapsed = _stage == ExportStage.Waiting ? TimeSpan.Zero : _clock.GetElapsedTime(_start, now);
            TimeSpan? remaining = null;
            if (_stage == ExportStage.Finished) remaining = TimeSpan.Zero;
            else if (_stage == ExportStage.Rendering && _rendered > 0 && _active?.IsCancellationRequested == false)
            {
                long ticks = _clock.GetElapsedTime(_renderStart, now).Ticks;
                decimal estimate = (decimal)ticks * (_total - _rendered) / _rendered;
                if (estimate >= 1 && estimate <= long.MaxValue) remaining = TimeSpan.FromTicks((long)estimate);
            }
            return new(_stage, _rendered, _total, elapsed, remaining)
            {
                CancelRequested = _active?.IsCancellationRequested == true
            };
        }
    }

    internal async Task<bool> TrackAsync(CancellationToken token, Func<CancellationToken, Task<bool>> run)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (_gate)
        {
            if (_stage != ExportStage.Waiting) throw new InvalidOperationException("Use new progress for each export.");
            _active = active;
            _start = _clock.GetTimestamp();
            _stage = ExportStage.Checking;
        }
        var outcome = ExportStage.Failed;
        try
        {
            bool accepted = await run(active.Token).ConfigureAwait(false);
            outcome = accepted ? ExportStage.Finished : ExportStage.Stopped;
            return accepted;
        }
        catch (OperationCanceledException)
        {
            outcome = ExportStage.Canceled;
            throw;
        }
        finally
        {
            Task callbacks;
            lock (_gate)
            {
                _closing = true;
                callbacks = _callbacks;
            }
            try { await callbacks.ConfigureAwait(false); }
            catch
            {
                outcome = ExportStage.Failed;
                throw;
            }
            finally
            {
                lock (_gate)
                {
                    _active = null;
                    _end = _clock.GetTimestamp();
                    _stage = outcome == ExportStage.Finished && _rendered != _total ? ExportStage.Stopped : outcome;
                }
            }
        }
    }

    internal void Prepare(int total)
    {
        lock (_gate)
        {
            _total = total;
            _stage = ExportStage.Preparing;
        }
    }

    internal void BeginRendering()
    {
        lock (_gate)
        {
            _renderStart = _clock.GetTimestamp();
            _stage = ExportStage.Rendering;
        }
    }

    internal void Rendered(int index)
    {
        lock (_gate)
        {
            // A still can select any intro frame. Seeks and retries cannot advance a sequence.
            if (_stage != ExportStage.Rendering || (_total != 1 && index != _rendered)) return;
            if (++_rendered == _total) _stage = ExportStage.Finishing;
        }
    }
}
