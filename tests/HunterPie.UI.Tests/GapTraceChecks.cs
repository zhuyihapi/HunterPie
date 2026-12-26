using HunterPie.UI.Diagnostics;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Threading;

internal static partial class Program
{
    private static void CheckRecordingModes()
    {
        var resources = System.Windows.Application.Current.Resources.MergedDictionaries;
        int initial = resources.Count;
        AddWidgetResources();
        var view = new HunterPie.Features.Settings.Views.SettingsView();
        while (resources.Count > initial)
            resources.RemoveAt(resources.Count - 1);
        var modes = (System.Windows.Controls.WrapPanel)view.FindName("RecordingModes");
        var log = new PerformanceLog(new RecordingClock()) { TraceOnStart = true };
        modes.DataContext = log;
        var labels = modes.Children.OfType<System.Windows.Controls.TextBlock>().ToArray();
        Pump(20);
        string off = labels[0].Text;
        string disabled = labels[1].Text;
        Check(modes.Visibility == System.Windows.Visibility.Collapsed && !string.IsNullOrEmpty(off)
            && !off.Contains("DEV_"), "localized modes hidden before Debug");
        StartRecording(log);
        Pump(20);
        Check(modes.Visibility == System.Windows.Visibility.Visible && labels[0].Text != off
            && labels[1].Text == disabled, "active trace and inactive allocation label");
        log.Profile(true);
        Pump(20);
        Check(labels[1].Text != disabled, "manual allocation capture updates mode");
        log.Profile(false);
        Pump(20);
        Check(labels[1].Text == disabled, "manual allocation stop updates mode");
        StopTwice(log);
        Pump(20);
        Check(modes.Visibility == System.Windows.Visibility.Collapsed, "recording labels hidden on stop");
    }

    private static void CheckSummary(string[] lines, bool traced, bool requireFrame = false)
    {
        const string ordinary = "utc,game,render_mode,wpf_tier,interval_ms,cpu_pct,working_set_mib,private_mib," +
            "allocated_mib,gc_pause_ms,ui_delay_max_ms,scan_count,scan_avg_ms,scan_max_ms,settings_hits," +
            "settings_misses,settings_max_ms,monster_count,party_size,gc0,gc1,gc2,config_writes,dispatcher_ms," +
            "overlay_intervals,overlay_avg_ms,overlay_max_ms,";
        const string markers = "callback_max_ms,callback_end_ms,last_scan_ms,probe_enqueue_ms,probe_start_ms," +
            "last_layout_ms,last_series_ms,";
        string expected = ordinary + (traced ? markers : "") + "method_name_losses,coalesced_ticks";
        string[] header = lines[0].Split(',');
        Check(lines[0] == expected && lines.Length > 1 && lines.Skip(1).All(row =>
            row.Split(',').Length == header.Length), "stable summary names and widths through stop");
        if (requireFrame)
        {
            int gap = Array.IndexOf(header, "callback_max_ms");
            int end = Array.IndexOf(header, "callback_end_ms");
            int layout = Array.IndexOf(header, "last_layout_ms");
            Check(lines.Skip(1).Select(row => row.Split(',')).Any(row =>
                double.Parse(row[gap], CultureInfo.InvariantCulture) > 0 &&
                double.Parse(row[end], CultureInfo.InvariantCulture) > 0 &&
                double.Parse(row[layout], CultureInfo.InvariantCulture) >= 0), "visible callback snapshot with layout");
        }
    }

    private static void CheckTracePreference()
    {
        string previous = Environment.GetEnvironmentVariable("HUNTERPIE_GAP_TRACE");
        var log = new PerformanceLog(new RecordingClock());
        try
        {
            Environment.SetEnvironmentVariable("HUNTERPIE_GAP_TRACE", "0");
            Check(!log.TraceOnStart.Value && !log.IsTracing && !log.IsRecording, "HUD trace defaults off");
            string ordinary = StartRecording(log);
            log.TraceOnStart.Value = true;
            Check(!log.IsTracing && log.GapTiming == null && !log.TraceOverride, "ordinary mode is frozen");
            StopTwice(log);
            CheckSummary(File.ReadAllLines(ordinary), false);
            log.TraceOnStart.Value = false;
            log.Toggle();
            Check(log.RestartPending, "restart queued before finish");
            log.TraceOnStart.Value = true;
            Until(() => log.IsRecording, "restart after preference change");
            string traced = Path.Combine(log.OutputFolder, log.Status);
            log.TraceOnStart.Value = false;
            Check(log.IsTracing && log.GapTiming != null && !log.IsProfiling && !log.TraceOverride,
                "queued start snapshots opt-in independently of profiling");
            StopTwice(log);
            Check(!log.IsTracing && log.GapTiming == null, "trace status clears at stop");
            CheckSummary(File.ReadAllLines(traced), true);
            log.Toggle();
            Until(() => log.IsRecording, "queued ordinary restart");
            Check(!log.IsTracing, "next recording honors opt-out");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HUNTERPIE_GAP_TRACE", previous);
            StopTwice(log);
        }
    }

    private static void CheckGapTrace()
    {
        CheckTracePreference();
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
