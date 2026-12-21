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
        public int Count, Pending, Failed;
        public long Bytes;
        public double Total, Max;
    }

    private readonly Dictionary<string, Totals> _methods = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private int _gen0 = GC.CollectionCount(0);
    private int _gen1 = GC.CollectionCount(1);
    private int _gen2 = GC.CollectionCount(2);
    private long _writes = ConfigManager.WriteCount;
    private long _queuedAt;
    private double _dispatchMs = -1;
    private TimeSpan? _previousFrame;
    private int _frames;
    private double _frameMs, _frameMax;

    public const string Columns = "gc0,gc1,gc2,config_writes,dispatcher_ms,overlay_intervals,overlay_avg_ms,overlay_max_ms";
    public const string MethodColumns = "utc,game,method,calls,async_returns,failures,total_ms,avg_ms,max_ms,sync_alloc_bytes";

    public void RecordMethod(ScanMeasurement sample)
    {
        lock (_methods)
        {
            if (!_methods.TryGetValue(sample.Name, out var totals))
                _methods.Add(sample.Name, totals = new());

            totals.Count++;
            totals.Total += sample.Elapsed.TotalMilliseconds;
            totals.Max = Math.Max(totals.Max, sample.Elapsed.TotalMilliseconds);
            totals.Bytes += sample.SynchronousBytes;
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
        // Never accumulate dispatcher work while the UI is blocked.
        if (Interlocked.CompareExchange(ref _queuedAt, Stopwatch.GetTimestamp(), 0) == 0)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                Interlocked.Exchange(ref _dispatchMs, Stopwatch.GetElapsedTime(Interlocked.Read(ref _queuedAt)).TotalMilliseconds);
                Interlocked.Exchange(ref _queuedAt, 0);
            }));
        }

        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long writes = ConfigManager.WriteCount;
        double dispatch = Interlocked.Exchange(ref _dispatchMs, -1);
        string counters;
        lock (_methods)
        {
            // The caller buffers these rows in memory. No file I/O under this lock.
            foreach (var (name, m) in _methods)
            {
                if (m.Count == 0)
                    continue;
                details.WriteLine(FormattableString.Invariant($"{timestamp},{game},{name},{m.Count},{m.Pending},{m.Failed},{m.Total:F3},{m.Total / m.Count:F3},{m.Max:F3},{m.Bytes}"));
                m.Count = m.Pending = m.Failed = 0;
                m.Total = m.Max = m.Bytes = 0;
            }

            counters = FormattableString.Invariant($"{g0 - _gen0},{g1 - _gen1},{g2 - _gen2},{writes - _writes},{dispatch:F2},{_frames},{_frameMs / Math.Max(1, _frames):F2},{_frameMax:F2}");
            _frameMax = _frameMs = 0;
            _frames = 0;
        }
        (_gen0, _gen1, _gen2, _writes) = (g0, g1, g2, writes);
        return counters;
    }
}
