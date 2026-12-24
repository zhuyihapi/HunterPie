using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal sealed class PerformanceCounters
{
    private struct Totals
    {
        public long Count, Pending, Failed, Measured;
        public long? Bytes;
        public double Total, Max;
    }

    internal const int MaxMethods = 512;
    internal const int ReservedMethods = 32;
    internal const int MaxKeyLength = 512;
    private readonly object _gate = new();
    private Dictionary<string, Totals> _methods = new();
    private Dictionary<string, Totals> _spare = new();
    private Totals _overflow;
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
    private long _frames;
    private double _frameMs, _frameMax;

    internal GapTrace? Trace { get; } = Environment.GetEnvironmentVariable("HUNTERPIE_GAP_TRACE") == "1"
        ? new(Dispatcher.CurrentDispatcher) : null;

    public string Columns => "gc0,gc1,gc2,config_writes,dispatcher_ms,overlay_intervals,overlay_avg_ms,overlay_max_ms,"
        + (Trace == null ? "" : GapTrace.Columns + ",") + "method_name_losses";

    public void Stop()
    {
        lock (_gate)
        {
            _stopped ??= Counts.Read();
            _probe?.Abort();
            Trace?.Stop();
        }
    }

    public void RecordMethod(ScanMeasurement sample)
    {
        lock (_gate)
        {
            // An asynchronous scan may have captured the delegate before Stop.
            if (_stopped != null)
                return;
            int limit = sample.Failed || sample.Elapsed.TotalMilliseconds >= 10
                ? MaxMethods : MaxMethods - ReservedMethods;
            bool overflow = sample.Name.Length > MaxKeyLength ||
                (_methods.Count >= limit && !_methods.ContainsKey(sample.Name));
            ref Totals totals = ref (overflow ? ref _overflow :
                ref CollectionsMarshal.GetValueRefOrAddDefault(_methods, sample.Name, out _));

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

        lock (_gate)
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
            Trace?.Frame(Stopwatch.GetTimestamp());
            _previousFrame = time;
        }
    }

    public string Take(string timestamp, string game, TextWriter details)
    {
        double dispatch = Interlocked.Exchange(ref _dispatchMs, -1);
        Counts previous, end;
        long frames;
        double frameMs, frameMax;
        GapTrace.Sample? gap;
        Dictionary<string, Totals> snapshot;
        Totals overflow;
        lock (_gate)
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

            snapshot = _methods;
            _methods = _spare;
            overflow = _overflow;
            _overflow = default;
            end = _stopped ?? Counts.Read();
            previous = _previous;
            _previous = end;
            (frames, frameMs, frameMax) = (_frames, _frameMs, _frameMax);
            _frameMax = _frameMs = 0;
            gap = Trace?.Take();
            _frames = 0;
        }

        // Only the recording worker takes snapshots. Reuse at most two bounded tables.
        string prefix = $"{timestamp},{game},";
        bool first = true;
        foreach (var (name, totals) in snapshot)
            Write(name, totals);
        if (overflow.Count > 0)
            Write("[other]", overflow);
        snapshot.Clear();
        _spare = snapshot;

        return string.Create(CultureInfo.InvariantCulture,
            $"{end.Gen0 - previous.Gen0},{end.Gen1 - previous.Gen1},{end.Gen2 - previous.Gen2},{end.Writes - previous.Writes},{dispatch:F2},{frames},{frameMs / Math.Max(1, frames):F2},{frameMax:F2},{(gap.HasValue ? gap.Value.ToString() + "," : "")}{overflow.Count}");

        void Write(string name, Totals m)
        {
            if (name.AsSpan().IndexOfAny(",\"\r\n") >= 0)
                name = "\"" + name.Replace("\"", "\"\"") + "\"";
            string payload = string.Create(CultureInfo.InvariantCulture,
                $"{name},{m.Count},{m.Pending},{m.Failed},{m.Total:F3},{m.Total / m.Count:F3},{m.Max:F3},{m.Bytes},{m.Measured}");
            if (details is IScanWriter scans)
                scans.WriteScan(prefix, payload, first);
            else
                details.WriteLine(prefix + payload);
            first = false;
        }
    }
}
