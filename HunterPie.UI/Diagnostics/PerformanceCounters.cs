using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal sealed class PerformanceCounters
{
    private sealed class Totals
    {
        public int Count, Pending, Failed, Measured;
        public long? Bytes;
        public double Total, Max;
    }

    private readonly Dictionary<string, Totals> _methods = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly record struct Counts(int Gen0, int Gen1, int Gen2, long Writes)
    {
        public static Counts Read() => new(GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), ConfigManager.WriteCount);
    }

    private Counts _previous = Counts.Read();
    private Counts? _stopped;
    private DispatcherOperation? _probe;
    private double _dispatchMs = -1;
    private TimeSpan? _previousFrame;
    private int _frames;
    private double _frameMs, _frameMax;

    public const string Columns = "gc0,gc1,gc2,config_writes,dispatcher_ms,overlay_intervals,overlay_avg_ms,overlay_max_ms";
    public const string MethodColumns = "utc,game,method,calls,async_returns,failures,total_ms,avg_ms,max_ms,sync_alloc_bytes,sync_alloc_calls";

    public void Stop()
    {
        lock (_methods)
        {
            _stopped ??= Counts.Read();
            _probe?.Abort();
        }
    }

    public void RecordMethod(ScanMeasurement sample)
    {
        lock (_methods)
        {
            // An asynchronous scan may have captured the delegate before Stop.
            if (_stopped != null)
                return;
            if (!_methods.TryGetValue(sample.Name, out var totals))
                _methods.Add(sample.Name, totals = new());

            totals.Count++;
            totals.Total += sample.Elapsed.TotalMilliseconds;
            totals.Max = Math.Max(totals.Max, sample.Elapsed.TotalMilliseconds);
            if (sample.SynchronousBytes is long bytes)
            {
                totals.Measured++;
                totals.Bytes = (totals.Bytes ?? 0) + bytes;
            }
            if (sample.Pending)
                totals.Pending++;
            if (sample.Failed)
                totals.Failed++;
        }
    }

    // Rendering fires once per widget with the same timestamp. Count each frame only once.
    public void RecordFrame(TimeSpan time)
    {
        if (_previousFrame == time)
            return;

        lock (_methods)
        {
            if (_stopped != null)
                return;
            if (_previousFrame is { } previous && time > previous)
            {
                double ms = (time - previous).TotalMilliseconds;
                _frames++;
                _frameMs += ms;
                _frameMax = Math.Max(_frameMax, ms);
            }
            _previousFrame = time;
        }
    }

    public string Take(string timestamp, string game, TextWriter details)
    {
        double dispatch = Interlocked.Exchange(ref _dispatchMs, -1);
        string counters;
        lock (_methods)
        {
            // Never accumulate dispatcher work or post another probe during exit.
            if (_stopped == null && _probe is not { Status: DispatcherOperationStatus.Pending })
            {
                long queuedAt = Stopwatch.GetTimestamp();
                _probe = _dispatcher.InvokeAsync(() =>
                {
                    Interlocked.Exchange(ref _dispatchMs, Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds);
                }, DispatcherPriority.Input);
            }

            // The caller buffers these rows in memory. No file I/O under this lock.
            foreach (var (name, m) in _methods)
            {
                if (m.Count == 0)
                    continue;
                details.WriteLine(FormattableString.Invariant($"{timestamp},{game},{name},{m.Count},{m.Pending},{m.Failed},{m.Total:F3},{m.Total / m.Count:F3},{m.Max:F3},{m.Bytes},{m.Measured}"));
                m.Count = m.Pending = m.Failed = m.Measured = 0;
                m.Total = m.Max = 0;
                m.Bytes = null;
            }

            Counts end = _stopped ?? Counts.Read();
            counters = FormattableString.Invariant($"{end.Gen0 - _previous.Gen0},{end.Gen1 - _previous.Gen1},{end.Gen2 - _previous.Gen2},{end.Writes - _previous.Writes},{dispatch:F2},{_frames},{_frameMs / Math.Max(1, _frames):F2},{_frameMax:F2}");
            _previous = end;
            _frameMax = _frameMs = 0;
            _frames = 0;
        }
        return counters;
    }
}
