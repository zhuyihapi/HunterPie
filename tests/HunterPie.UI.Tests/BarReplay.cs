using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Game.Enums;
using HunterPie.UI.Diagnostics;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using HunterPie.UI.Overlay.Widgets.Monster.Views;
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal static partial class Program
{
    // Drive the selection output directly so inference and memory polling cannot
    // change the target sequence. No damage plots or game connection required.
    private static void ReplayBars(Window window, MonsterWidgetConfig config)
    {
        config.AutoHideParts.Value = false;
        config.AutomaticallyHideAilments.Value = false;
        string lists = Environment.GetEnvironmentVariable("HUNTERPIE_BAR_LISTS") ?? "both";
        if (lists is not ("none" or "parts" or "status" or "both"))
            throw new ArgumentException("HUNTERPIE_BAR_LISTS must be none, parts, status or both");
        var model = new MonstersViewModel(config);
        BossMonsterViewModel Make(int hp)
        {
            var m = new BossMonsterViewModel(config) { Name = "Fixture", MaxHealth = 100, Health = hp, IsAlive = true, TargetType = Target.Self };
            for (int i = 0; i < (lists is "both" or "parts" ? 16 : 0); i++)
                m.Parts.Add(new(config) { Name = "Part", IsEnabled = true, IsKnownPart = true,
                    Type = PartType.Breakable, MaxHealth = 100, Health = hp, IsPartBroken = hp == 40 });
            for (int i = 0; i < (lists is "both" or "status" ? 12 : 0); i++)
                m.Ailments.Add(new(config) { Name = "Status", MaxBuildup = 100, Buildup = hp });
            model.Monsters.Add(m);
            return m;
        }

        var a = Make(80);
        var b = Make(40);
        long construction = Stopwatch.GetTimestamp();
        var view = new MonstersView { DataContext = model };
        window.Content = view;
        window.Show();
        window.UpdateLayout();
        var bar = ((Grid)view.Content).Children.OfType<BossMonsterView>().Single();
        Console.WriteLine(FormattableString.Invariant($"BUILD,{Stopwatch.GetElapsedTime(construction).TotalMilliseconds:F3}"));
        long previous = 0, selected = 0, rendered = 0, origin = 0;
        var maxima = new double[120];
        BossMonsterViewModel expected = null;
        int staleFill = 0;
        string mode = Environment.GetEnvironmentVariable("HUNTERPIE_BAR_DEBUG");
        PerformanceLog log = null;
        void Layout(object sender, EventArgs args) => log.GapTiming?.Layout();
        if (mode != null)
        {
            if (mode is not ("ordinary" or "trace"))
                throw new ArgumentException("HUNTERPIE_BAR_DEBUG must be ordinary or trace");
            log = new PerformanceLog { TraceOnStart = mode == "trace" };
            StartRecording(log);
            if (log.IsTracing != (mode == "trace") || log.IsProfiling)
                throw new InvalidOperationException("Unexpected recording mode. Clear HUNTERPIE_GAP_TRACE.");
            if (log.IsTracing)
                view.LayoutUpdated += Layout;
        }
        void Frame(object sender, EventArgs args)
        {
            log?.RecordFrame(((RenderingEventArgs)args).RenderingTime);
            long now = Stopwatch.GetTimestamp();
            if (previous != 0)
            {
                int second = (int)Stopwatch.GetElapsedTime(origin, now).TotalSeconds;
                if (second >= maxima.Length) throw new TimeoutException();
                maxima[second] = Math.Max(maxima[second], Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            }
            previous = now;
            if (expected != null && rendered == 0 && bar.DataContext == expected && bar.HealthGauge.IsVisible &&
                bar.HealthGauge.Current == expected.Health && bar.HealthGauge.Max == expected.MaxHealth)
            {
                rendered = now;
                if (bar.HealthGauge.AnimatedCurrent != expected.Health)
                    staleFill++;
            }
        }

        void Run(string phase, int count, bool steady)
        {
            Array.Clear(maxima);
            staleFill = 0;
            previous = 0;
            origin = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                // Repeated A/B/A returns, rapid changes, compact and despawn.
                int step = i % 6;
                if (!steady && step == 0)
                {
                    model.Monster = null;
                    Pump(35);
                }
                log?.RecordScan(TimeSpan.Zero);
                a.Health = 80 - i % 10;
                b.Health = 40 - i % 10;
                expected = steady || i % 2 == 0 ? a : b;
                rendered = 0;
                var pause = GC.GetTotalPauseDuration();
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                selected = Stopwatch.GetTimestamp();
                if (!steady && step == 4) model.Monsters.Remove(b);
                model.Monster = expected;
                long bound = Stopwatch.GetTimestamp();
                window.UpdateLayout();
                long layout = Stopwatch.GetTimestamp();
                while (rendered == 0 && Stopwatch.GetElapsedTime(selected).TotalSeconds < 3)
                    Pump(2);
                if (rendered == 0) throw new InvalidOperationException("Incorrect full bar");
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                double gc = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
                double latency = Stopwatch.GetElapsedTime(selected, rendered).TotalMilliseconds;
                double binding = Stopwatch.GetElapsedTime(selected, bound).TotalMilliseconds;
                double layoutMs = Stopwatch.GetElapsedTime(bound, layout).TotalMilliseconds;
                Console.WriteLine(FormattableString.Invariant(
                    $"BAR,{phase},{i},{latency:F3},{allocated},{binding:F3},{layoutMs:F3},{gc:F3}"));
                if (expected.Parts.Count > 0 && Find<BossMonsterBreakablePartView>(bar)?.DataContext != expected.Parts[0] ||
                    expected.Ailments.Count > 0 && Find<BossMonsterAilmentView>(bar)?.DataContext != expected.Ailments[0])
                    throw new InvalidOperationException("Stale part or status");
                if (!steady && step == 4) model.Monsters.Add(b);
                Pump(step == 2 ? 5 : Math.Max(5, 220 - (int)Stopwatch.GetElapsedTime(selected).TotalMilliseconds));
            }
            if (!steady)
                Console.WriteLine($"FILL,{phase},{staleFill}");
            int full = (int)Stopwatch.GetElapsedTime(origin).TotalSeconds;
            for (int j = 0; j < full; j++)
                Console.WriteLine(FormattableString.Invariant($"WINDOW,{phase},{j},{maxima[j]:F3}"));
        }

        CompositionTarget.Rendering += Frame;
        try
        {
            Run("cold", 1, false);
            var cpu = Environment.CpuUsage.TotalTime;
            long bytes = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            Run("steady", 60, true);
            Run("warm", 60, false);
            if (log != null)
            {
                double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
                double pct = 100 * (Environment.CpuUsage.TotalTime - cpu).TotalSeconds / seconds / Environment.ProcessorCount;
                double rate = (GC.GetTotalAllocatedBytes(true) - bytes) / seconds / 1048576;
                Console.WriteLine(FormattableString.Invariant($"DEBUG,{mode},{seconds:F3},{pct:F3},{rate:F3}"));
            }
            Console.WriteLine("PASS correct part and status contexts");
        }
        finally
        {
            CompositionTarget.Rendering -= Frame;
            if (log != null)
            {
                view.LayoutUpdated -= Layout;
                StopTwice(log);
            }
            model.Monster = null;
            model.Monsters.Clear();
            foreach (var monster in new[] { a, b })
            {
                foreach (var part in monster.Parts) part.Dispose();
                foreach (var ailment in monster.Ailments) ailment.Dispose();
            }
        }
    }
}
