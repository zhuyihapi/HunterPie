using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal enum HudPhase { FirstShow, Retarget, Stage, Steady }
internal enum HudPoint { Enqueue, Dispatch, Applied, Layout, Render }

internal sealed class HudTiming : IDisposable
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("HUNTERPIE_HUD_PROBE") == "1";
    private static HudTiming? _current;
    public static HudTiming? Current => Volatile.Read(ref _current);
    private readonly MeterListener _listener = new();
    private readonly Histogram _starts = new();
    private readonly Histogram[,] _times = new Histogram[4, 5];
    private long _reads, _replaced;
    private int _hasReads;
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly TimeSpan _pause = GC.GetTotalPauseDuration();
    private long _endPauseTicks = -1;

    internal sealed class Histogram
    {
        // One millisecond ceilings up to two seconds plus an overflow bucket.
        private readonly long[] _bins = new long[2002];
        public void Add(double ms) =>
            Interlocked.Increment(ref _bins[(int)Math.Clamp(Math.Ceiling(ms), 0, 2001)]);

        public string Summary()
        {
            long total = 0;
            foreach (long count in _bins)
                total += count;
            if (total == 0)
                return "";
            string Percentile(int percentile)
            {
                long rank = (total * percentile + 99) / 100;
                for (int i = 0; i <= 2000; i++)
                    if ((rank -= _bins[i]) <= 0)
                        return i.ToString();
                return ">2000";
            }
            return $"n={total} p50={Percentile(50)} p95={Percentile(95)} p99={Percentile(99)} ms";
        }
    }

    public HudTiming()
    {
        for (int i = 0; i < _times.GetLength(0); i++)
            for (int j = 0; j < _times.GetLength(1); j++)
                _times[i, j] = new();
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "HunterPie.Memory" && instrument.Name == "native.reads")
            {
                Interlocked.Exchange(ref _hasReads, 1);
                listener.EnableMeasurementEvents(instrument);
            }
            if (instrument.Meter.Name == "HunterPie.Scan" && instrument.Name == "scan.interval")
                listener.EnableMeasurementEvents(instrument);
        };
        _listener.SetMeasurementEventCallback<long>((_, count, _, _) => Interlocked.Add(ref _reads, count));
        _listener.SetMeasurementEventCallback<double>((_, ms, _, _) => _starts.Add(ms));
        _listener.Start();
        Volatile.Write(ref _current, this);
    }

    public void Replaced() => Interlocked.Increment(ref _replaced);

    public void Record(HudPhase phase, HudPoint point, long sample, long now)
    {
        if (sample >= _start && this == Current && now >= sample)
            _times[(int)phase, (int)point].Add(Stopwatch.GetElapsedTime(sample, now).TotalMilliseconds);
    }

    public IEnumerable<string> Summary()
    {
        long end = Interlocked.Read(ref _endPauseTicks);
        var pause = (end < 0 ? GC.GetTotalPauseDuration() : TimeSpan.FromTicks(end)) - _pause;
        string reads = _hasReads == 0 ? "unavailable" : Interlocked.Read(ref _reads).ToString();
        yield return FormattableString.Invariant($"HUD reads={reads} replaced={_replaced} gc_pause_ms={pause.TotalMilliseconds:F2}");
        if (_starts.Summary() is { Length: > 0 } starts)
            yield return $"HUD scan.interval {starts}";
        foreach (HudPhase phase in Enum.GetValues<HudPhase>())
            foreach (HudPoint point in Enum.GetValues<HudPoint>())
                if (_times[(int)phase, (int)point].Summary() is { Length: > 0 } text)
                    yield return $"HUD {phase}.{point} {text}";
    }

    public void Dispose()
    {
        // Summary may run after a slow export. Freeze the counter at detach.
        if (Interlocked.CompareExchange(ref _endPauseTicks, GC.GetTotalPauseDuration().Ticks, -1) != -1)
            return;
        Interlocked.CompareExchange(ref _current, null, this);
        _listener.Dispose();
    }
}
