using HunterPie.UI.Diagnostics;
using System;
using System.Diagnostics;
using System.Windows.Threading;

internal static partial class Program
{
    private static void CheckGapTrace()
    {
        var trace = new GapTrace(Dispatcher.CurrentDispatcher);
        trace.Scan();
        trace.Scan();
        trace.Layout();
        trace.Series();
        long start = Stopwatch.GetTimestamp();
        trace.Frame(start);
        Check(trace.Take().Gap == 0, "first callback has no interval");
        trace.Frame(start + Stopwatch.Frequency / 5);
        trace.Frame(start + Stopwatch.Frequency / 4);
        var worst = trace.Take();
        Check(Math.Abs(worst.Gap - 200) < .01 && worst.Started == -1 &&
            worst.Queued <= worst.Scan && worst.Layout >= worst.Scan && worst.Series >= worst.Layout,
            "retain worst callback and pending probe across summary boundary");
        Pump(30);
        trace.Frame(start + Stopwatch.Frequency / 2);
        var next = trace.Take();
        Check(next.Started >= next.Queued && trace.Take().Gap == 0, "completed probe and drained interval");
        trace.Stop();
        trace.Scan();
        trace.Frame(start + Stopwatch.Frequency);
        Check(trace.Take().Scan == worst.Scan, "stop rejects new probes");
    }
}
