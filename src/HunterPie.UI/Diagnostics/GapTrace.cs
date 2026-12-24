using System;
using System.Diagnostics;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

// One snapshot per summary interval. Keep the preceding frame and latest
// activity across interval boundaries so long stalls aren't split at a tick.
internal sealed class GapTrace(Dispatcher dispatcher)
{
    private readonly long _origin = Stopwatch.GetTimestamp();
    private readonly object _gate = new();
    private DispatcherOperation? _pending;
    private bool _stopped;
    private long _frame, _scan, _queued, _started, _layout, _series;
    private Sample _worst;

    internal const string Columns = "callback_max_ms,callback_end_ms,last_scan_ms,probe_enqueue_ms,probe_start_ms,last_layout_ms,last_series_ms";

    internal readonly record struct Sample(double Gap, double End, double Scan, double Queued,
        double Started, double Layout, double Series)
    {
        public override string ToString() => FormattableString.Invariant(
            $"{Gap:F3},{End:F3},{Scan:F3},{Queued:F3},{Started:F3},{Layout:F3},{Series:F3}");
    }

    private double Relative(long ticks) => ticks == 0 ? -1 : Stopwatch.GetElapsedTime(_origin, ticks).TotalMilliseconds;

    internal void Scan()
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            _scan = Stopwatch.GetTimestamp();
            if (_pending is { Status: DispatcherOperationStatus.Pending or DispatcherOperationStatus.Executing })
                return;
            _queued = Stopwatch.GetTimestamp();
            _started = 0;
            _pending = dispatcher.InvokeAsync(Start, DispatcherPriority.Input);
        }
    }

    private void Start()
    {
        lock (_gate)
            _started = Stopwatch.GetTimestamp();
    }

    internal void Layout() { lock (_gate) _layout = Stopwatch.GetTimestamp(); }
    internal void Series() { lock (_gate) _series = Stopwatch.GetTimestamp(); }

    internal void Frame(long now)
    {
        lock (_gate)
        {
            if (_frame != 0)
            {
                double gap = Stopwatch.GetElapsedTime(_frame, now).TotalMilliseconds;
                if (gap > _worst.Gap)
                    _worst = new(gap, Relative(now), Relative(_scan), Relative(_queued),
                        Relative(_started), Relative(_layout), Relative(_series));
            }
            _frame = now;
        }
    }

    internal Sample Take()
    {
        lock (_gate)
        {
            var result = _worst;
            _worst = default;
            return result;
        }
    }

    internal void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            _pending?.Abort();
        }
    }
}
