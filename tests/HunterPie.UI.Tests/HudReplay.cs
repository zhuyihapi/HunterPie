using HunterPie.UI.Diagnostics;
using HunterPie.UI.Overlay.Views;
using HunterPie.UI.Overlay.Widgets.Damage.Controllers;
using HunterPie.UI.Overlay.Widgets.Monster;
using Gauge = HunterPie.UI.Controls.Progress.Gauge;
using LiveCharts;
using LiveCharts.Wpf;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

internal static partial class Program
{
    private static void CheckLayoutSubscription(WidgetView widget, PerformanceLog log, WriteGate gate, Func<int> layouts)
    {
        void CheckLayout(bool subscribed, string phase)
        {
            int before = layouts();
            widget.InvalidateArrange();
            widget.UpdateLayout();
            Check(widget.IsVisible && (layouts() > before) == subscribed, phase);
        }

        string previous = Environment.GetEnvironmentVariable("HUNTERPIE_GAP_TRACE");
        string idle = log.Status;
        try
        {
            Environment.SetEnvironmentVariable("HUNTERPIE_GAP_TRACE", "1");
            string path = StartRecording(log);
            Check(log.TraceOverride && log.IsTracing && !log.TraceOnStart.Value, "override leaves preference off");
            Environment.SetEnvironmentVariable("HUNTERPIE_GAP_TRACE", null);
            CheckLayout(true, "visible widget traces layout");
            var frames = new HashSet<TimeSpan>();
            void Frame(object sender, EventArgs args) => frames.Add(((RenderingEventArgs)args).RenderingTime);
            CompositionTarget.Rendering += Frame;
            try
            {
                Until(() => frames.Count >= 3, "visible widget rendered distinct frames");
            }
            finally
            {
                CompositionTarget.Rendering -= Frame;
            }
            widget.Hide();
            int hidden = layouts();
            Pump(30);
            Check(layouts() == hidden, "hidden widget suspends trace layout");
            widget.Show();
            CheckLayout(true, "visible widget resumes tracing");
            Task drain = log.Stop();
            Until(() => gate.Entered, "final recording write held");
            Check(!drain.IsCompleted, "writer still draining");
            CheckLayout(false, "visible widget detaches during drain");
            gate.Release();
            Until(() => log.Status == idle, "recording finished");
            CheckSummary(System.IO.File.ReadAllLines(path), true, requireFrame: true);
            CheckLayout(false, "visible widget stays detached after finish");
            log.TraceOnStart.Value = true;
            StartRecording(log);
            Check(!log.TraceOverride && log.IsTracing, "saved preference works without override");
            CheckLayout(true, "visible widget traces layout again after restart");
        }
        finally
        {
            gate.Release();
            Environment.SetEnvironmentVariable("HUNTERPIE_GAP_TRACE", previous);
            log.Stop().WaitAsync(Watchdog).GetAwaiter().GetResult();
        }
    }

    private static void CheckTopmost(HunterPie.UI.Overlay.Widgets.Monster.ViewModels.MonstersViewModel model)
    {
        var context = new HunterPie.UI.Overlay.ViewModels.WidgetContext(model, new(), new(),
            GameStub.Create<HunterPie.UI.Overlay.Service.IOverlayState>(_ => false));
        using var gate = new WriteGate();
        var log = new PerformanceLog(open: file => new TestWriter(file, gate.Block));
        int layouts = 0;
        var widget = new WidgetView(log, (_, _) => { layouts++; log.GapTiming?.Layout(); }) { ShowActivated = false };
        widget.PART_Content.ClearValue(System.Windows.Controls.ContentControl.ContentTemplateProperty);
        widget.DataContext = context;
        var timer = (DispatcherTimer)widget.GetType().GetField("_topmost",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(widget);
        try
        {
            widget.Show();
            Pump(40);
            Check(timer.IsEnabled && context.RenderTime == 0, "topmost maintenance independent of diagnostics");
            CheckLayoutSubscription(widget, log, gate, () => layouts);
            context.DevelopmentSettings.IsRenderTimeEnabled.Value = true;
            Until(() => context.RenderTime > 0, "frame metrics resume on demand");
            widget.Hide();
            Check(!timer.IsEnabled, "hidden widget suspends maintenance");
            widget.Show();
            Check(timer.IsEnabled, "shown widget resumes maintenance");
        }
        finally
        {
            widget.Close();
        }
        Check(!timer.IsEnabled, "closed widget releases timer");
    }

    private static void CheckHudTiming()
    {
        var histogram = new HudTiming.Histogram();
        for (int i = 1; i <= 100; i++)
            histogram.Add(i == 100 ? 3000 : i - .5);
        Check(histogram.Summary() == "n=100 p50=50 p95=95 p99=99 ms", "individual HUD percentiles");
        using var meter = new System.Diagnostics.Metrics.Meter("HunterPie.Memory");
        var reads = meter.CreateCounter<long>("native.reads");
        using var scanner = new System.Diagnostics.Metrics.Meter("HunterPie.Scan");
        var intervals = scanner.CreateHistogram<double>("scan.interval");
        var feed = new HealthFeed();
        var gauge = new Gauge();
        var presentation = new HealthPresentation(gauge);
        using var timing = new HudTiming();
        reads.Add(42);
        intervals.Record(50.1);
        Check(timing.Summary().First().Contains("reads=42 ") &&
            timing.Summary().Any(s => s.Contains("scan.interval n=1 p50=51")), "optional meters feed only aggregate counts");
        presentation.Bind(feed);
        Task.Run(() =>
        {
            for (int i = 1; i <= 200; i++)
                feed.Publish(new(i, i * 2, Stopwatch.GetTimestamp(), 1));
        }).GetAwaiter().GetResult();
        Pump(40);
        Check(gauge.Current == 200 && gauge.Max == 400, "one complete latest health pair");
        feed.Publish(new(10, 20, Stopwatch.GetTimestamp(), 2));
        Pump(40);
        Check(timing.Summary().Any(s => s.Contains("Stage.Applied n=1")), "stage timing isolated");
        feed.Close();
        feed.Publish(new(99, 100, Stopwatch.GetTimestamp(), 2));
        Pump(40);
        Check(gauge.Current == 0 && feed.Latest == null, "detach rejects late health");
        presentation.Bind(null);

        timing.Dispose();
        string[] stopped = timing.Summary().ToArray();
        for (int i = 0; i < 4; i++)
            GC.Collect();
        timing.Dispose();
        Check(stopped.SequenceEqual(timing.Summary()), "stopped HUD summary excludes drain-time GC pauses");
    }

    private static void ReplayHud(Window window, Action<int> update, Func<Gauge> gauge, int run)
    {
        using var process = Process.GetCurrentProcess();
        var chart = new CartesianChart
        {
            Series = new SeriesCollection(), DisableAnimations = true, Hoverable = false, DataTooltip = null
        };
        var host = new Window { Content = chart, Width = 400, Height = 240, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            foreach (bool charts in run % 2 == 0 ? new[] { true, false } : new[] { false, true })
            {
                chart.Series.Clear();
                var plots = new DamagePlot[8];
                for (int i = 0; i < plots.Length; i++)
                {
                    var line = new LineSeries { PointGeometry = null, LineSmoothness = 0, Fill = Brushes.Transparent };
                    plots[i] = new DamagePlot(line);
                    chart.Series.Add(line);
                }
                if (charts) host.Show(); else host.Hide();
                var totals = new int[8];
                double[] apply = new double[80], layout = new double[80];
                var gaps = new List<double>();
                long last = 0;
                int late = 0;
                void Frame(object sender, EventArgs args)
                {
                    long now = Stopwatch.GetTimestamp();
                    if (last != 0)
                        gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                    last = now;
                }

                void Tick(int i)
                {
                    long sample = Stopwatch.GetTimestamp();
                    Task.Run(() => update(i)).GetAwaiter().GetResult();
                    for (int j = 0; j < plots.Length; j++)
                    {
                        totals[j] += j + 1;
                        plots[j].Append(new Point(i + 1, totals[j]), double.PositiveInfinity);
                    }
                    if (charts) chart.Update(false, true);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    long bound = Stopwatch.GetTimestamp();
                    window.UpdateLayout();
                    if (charts) host.UpdateLayout();
                    long end = Stopwatch.GetTimestamp();
                    if (i >= 0)
                    {
                        apply[i] = Stopwatch.GetElapsedTime(sample, bound).TotalMilliseconds;
                        layout[i] = Stopwatch.GetElapsedTime(bound, end).TotalMilliseconds;
                    }
                    Pump(16);
                    bool visible = i % 8 != 0;
                    bool Ready() => gauge().IsVisible == visible && (!visible || gauge().Current == 100 - (i & 31));
                    if (!Ready())
                    {
                        if (i >= 0)
                            late++;
                        long wait = Stopwatch.GetTimestamp();
                        while (!Ready() && Stopwatch.GetElapsedTime(wait).TotalMilliseconds < 500)
                            Pump(5);
                        if (!Ready())
                            throw new InvalidOperationException($"Stale HUD at {i}");
                    }
                }
                for (int i = -8; i < 0; i++) Tick(i);
                Pump(550);
                using var measurements = new HudTiming();

                process.Refresh();
                long memory = process.PrivateMemorySize64;
                var cpu = process.TotalProcessorTime;
                var gc = GC.GetTotalPauseDuration();
                long bytes = GC.GetTotalAllocatedBytes(true);
                long start = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += Frame;
                try
                {
                    for (int i = 0; i < apply.Length; i++) Tick(i);
                }
                finally
                {
                    CompositionTarget.Rendering -= Frame;
                }
                double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
                long allocated = GC.GetTotalAllocatedBytes(true) - bytes;
                double pause = (GC.GetTotalPauseDuration() - gc).TotalMilliseconds;
                process.Refresh();
                double percent = 100 * (process.TotalProcessorTime - cpu).TotalSeconds / seconds / Environment.ProcessorCount;
                Check(totals.Sum() == 88 * 36 && plots.All(p => p.Count == 88), "all eight cumulative streams intact");
                double P(IEnumerable<double> values, double fraction)
                {
                    var sorted = values.Order().ToArray();
                    return sorted.Length == 0 ? double.NaN : sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
                }
                Console.WriteLine(FormattableString.Invariant($"REPLAY,{run},{HudTiming.Enabled},{charts},{seconds:F3},{percent:F3},{process.PrivateMemorySize64 - memory},{allocated / seconds / 1048576:F2},{pause:F2},{P(apply,.95):F2},{P(layout,.95):F2},{P(gaps,.99):F2},{P(gaps,1):F2},{P(gaps.Take(gaps.Count/2),.95):F2},{P(gaps.Skip(gaps.Count/2),.95):F2},{late}"));
                foreach (string line in measurements.Summary())
                    Console.WriteLine(line);
            }
        }
        finally
        {
            host.Close();
        }
    }
}
