using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Game.Enums;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Diagnostics;
using HunterPie.UI.Overlay.Service;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private sealed class TraceMonster(MonsterWidgetConfig config, WildsEntity entity) : BossMonsterViewModel(config)
    {
        internal override WildsEntity TraceEntity => entity;
    }

    private static void CheckWildsWidgetVisibility()
    {
        var stage = new WildsStage(7);
        var trace = new WildsTrace(new RecordingClock());
        var probe = new WildsWidgetProbe(trace, () => stage);
        var model = new MonstersViewModel(new MonsterWidgetConfig());
        var context = new WidgetContext(model, new(), new(), GameStub.Create<IOverlayState>(_ => false));
        var content = new Border { Visibility = Visibility.Hidden };
        var window = new Window { Content = content, Width = 80, Height = 60, ShowInTaskbar = false };
        try
        {
            window.Show();
            probe.Attach(content, context);
            content.Visibility = Visibility.Visible;
            model.Config.Enabled.Value = false;
            content.Visibility = Visibility.Hidden;
            model.Config.Enabled.Value = true;
            content.Visibility = Visibility.Visible;
            var reasons = trace.Take().Where(e => e.Step == WildsStep.Widget).Select(e => e.Reason);
            Check(reasons.SequenceEqual(new[] { WildsReason.WidgetHidden, WildsReason.WidgetVisible,
                WildsReason.WidgetDisabled, WildsReason.WidgetVisible }), "initial hidden WPF content, disable and recovery");
            model.Config.ShowOnlyTarget.Value = true;
            var monster = new TraceMonster(model.Config, new(stage, 42)) { Health = 100 };
            model.Monsters.Add(monster);
            trace.Take();
            Task.Run(() =>
            {
                model.Monster = monster;
                model.Monster = null;
                model.Monster = monster;
            }).WaitAsync(Watchdog).GetAwaiter().GetResult();
            probe.Attach(null, null);
            model.Monster = null;
            var changes = trace.Take().Select(row => row.Reason);
            Check(changes.SequenceEqual(new[] { WildsReason.Selected, WildsReason.BarVisible,
                WildsReason.NoSelection, WildsReason.TargetOnly, WildsReason.Selected, WildsReason.BarVisible }),
                "worker transitions survive immediate detach without a dispatcher tick");
            content.Visibility = Visibility.Hidden;
            model.Config.ShowOnlyTarget.Value = false;
            Check(trace.Take() == null, "detached widget no longer observes WPF or settings changes");

            content.Visibility = Visibility.Visible;
            model.Config.ShowOnlyTarget.Value = true;
            probe.Attach(content, context);
            trace.Take();
            Task.Run(() => model.Monster = monster).WaitAsync(Watchdog).GetAwaiter().GetResult();
            probe.Attach(null, null);
            trace.Stop();
            Check(trace.Take().Select(row => row.Reason).SequenceEqual(new[] { WildsReason.Selected, WildsReason.BarVisible }),
                "final worker selection survives Stop");
        }
        finally
        {
            probe.Attach(null, null);
            window.Close();
        }
    }

    private static void CheckStableCandidates()
    {
        var clock = new RecordingClock();
        var trace = new WildsTrace(clock);
        var stage = new WildsStage(7);
        var slots = Enumerable.Range(1, 700).Select(i => (nint)i).ToArray();
        var rows = new List<WildsRow>();
        for (int second = 0; second < 120; second++)
        {
            for (int pass = 0; pass < 5; pass++)
            {
                trace.Snapshot(stage, slots, WildsReason.Empty);
                foreach (var slot in slots)
                    trace.Candidate(stage, slot, WildsReason.WrongMagic);
                clock.Advance(TimeSpan.FromMilliseconds(200));
            }
            rows.AddRange(trace.Take() ?? []);
            if (second == 0 || second == 60)
                Check(rows.Count(r => r.Reason == WildsReason.WrongMagic) == (second == 0 ? 700 : 1400),
                    "first observations and periodic summaries arrive promptly");
        }
        trace.Candidate(stage, 1, WildsReason.Accepted, 42);
        var entity = new WildsEntity(stage, 42);
        trace.Publish(entity, 1, false);
        trace.Terminal(entity, false, true);
        rows.AddRange(trace.Take());
        Check(rows.TakeLast(4).Select(r => r.Reason).SequenceEqual(new[] { WildsReason.WrongMagic,
            WildsReason.Accepted, WildsReason.Published, WildsReason.Death }) &&
            rows.TakeLast(4).All(r => r.Entity == 1), "late acceptance drains the same key before publication and death");
        trace.Snapshot(stage, slots.Skip(2).ToArray(), WildsReason.Empty);
        var departed = trace.Take();
        Check(departed.Any(r => r.Entity == 2), "departure drains its slot");
        rows.AddRange(departed);
        rows.AddRange(trace.Take(flush: true));
        var groups = rows.Where(r => r.Reason == WildsReason.WrongMagic).GroupBy(r => r.Entity);
        Check(groups.Count() == 700 && groups.All(group => group.Sum(r => r.Count) == 600 &&
            group.First().First == DateTime.UnixEpoch && group.Last().Last == DateTime.UnixEpoch.AddMilliseconds(119800) &&
            group.All(r => r.Last - r.First == TimeSpan.FromMilliseconds((r.Count - 1) * 200))),
            "all rejection counts and UTC ranges survive ordinary drains");
        int bytes = rows.Sum(r => PerformanceLog.FormatEvent(r).Length + 2);
        Check(bytes < 300000, $"bounded two-minute ASCII CSV replay ({bytes} bytes)");
        trace.Candidate(stage, 3, WildsReason.WrongMagic);
        trace.Enter(new(8));
        Check(trace.Take().First().Entity == 3, "stage change drains pending repeats");
        trace.Snapshot(stage, slots, WildsReason.Empty);
        trace.Candidate(stage, 4, WildsReason.Disabled);
        trace.Take();
        trace.Candidate(stage, 4, WildsReason.Disabled);
        trace.Stop();
        Check(trace.Take().Single().Reason == WildsReason.Disabled, "stop drains pending repeats");
    }

    private static void ReplayCandidateLoad(string folder)
    {
        using var process = Process.GetCurrentProcess();
        foreach (bool debug in new[] { false, true, true, false })
        {
            var log = new PerformanceLog(folder: folder);
            string path = debug ? StartRecording(log) : null;
            var stage = new WildsStage(101);
            var scans = new List<double>();
            var delays = new List<double>();
            var cpu = process.TotalProcessorTime;
            process.Refresh();
            long memory = process.PrivateMemorySize64;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int slot = 1; slot <= 525; slot++)
                    WildsTrace.Current?.Candidate(stage, slot, slot % 9 == 0 ? WildsReason.WrongCategory :
                        WildsReason.MagicUnavailable, slot % 9 == 0 ? 1234 : null);
                var elapsed = Stopwatch.GetElapsedTime(start);
                scans.Add(elapsed.TotalMilliseconds);
                if (debug)
                {
                    log.RecordScan(elapsed);
                    Measurements(new("Discovery", elapsed, null, false, false));
                }
                start = Stopwatch.GetTimestamp();
                Pump(200);
                delays.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds - 200);
            }
            if (debug)
                StopTwice(log);
            process.Refresh();
            double percent = (process.TotalProcessorTime - cpu).TotalSeconds * 100 /
                (Environment.ProcessorCount * watch.Elapsed.TotalSeconds);
            scans.Sort();
            delays.Sort();
            Console.WriteLine($"PACED debug={debug} cpu={percent:F4} scan99={scans[98]:F4} pump99={delays[98]:F3} privateDelta={process.PrivateMemorySize64 - memory}");
            if (debug)
                foreach (string stream in new[] { "csv", "events.csv", "scans.csv", "hp-session" })
                    Console.WriteLine($"PACED {stream} {new FileInfo(Path.ChangeExtension(path, stream)).Length}");
            Pump(100);
        }
    }

    private static void CheckCandidateFiles(string folder)
    {
        var clock = new RecordingClock();
        var trace = new WildsTrace(clock);
        void Replay(WildsReason reason, int rows, int total, int? id)
        {
            string baseline = Path.Combine(folder, reason + ".legacy.csv");
            string compact = Path.Combine(folder, reason + ".compact.csv");
            using (var before = File.CreateText(baseline))
            using (var after = File.CreateText(compact))
            {
                before.WriteLine(EventCsv.Legacy);
                after.WriteLine(EventCsv.Compact);
                for (int start = 0; start < rows; start += 700)
                {
                    var stage = new WildsStage(101);
                    trace.Enter(stage);
                    int size = Math.Min(700, rows - start);
                    for (int pass = 0; pass <= total / rows; pass++)
                    {
                        for (int slot = 1; slot <= size; slot++)
                            if (pass < total / rows || start + slot <= total % rows)
                                trace.Candidate(stage, slot, reason, id);
                        clock.Advance(TimeSpan.FromTicks(2000001));
                    }
                    var batch = trace.Take();
                    Check(batch.Count == size + 1 && batch[0].Reason == WildsReason.Entered &&
                        batch.Skip(1).All(r => r.Reason == reason), "dense discovery without losses");
                    foreach (var row in batch.Skip(1))
                    {
                        before.WriteLine(PerformanceLog.FormatEvent(row));
                        after.WriteLine(EventCsv.Format(row));
                    }
                }
            }
            long oldBytes = new FileInfo(baseline).Length;
            long newBytes = new FileInfo(compact).Length;
            var original = File.ReadLines(baseline).Skip(1);
            Check(original.Sum(r => int.Parse(r.Split(',')[8])) == total &&
                original.SequenceEqual(File.ReadLines(compact).Skip(1).Select(EventCsv.Expand)) &&
                newBytes * 10 <= oldBytes * 4, $"{reason} replay bytes {oldBytes} -> {newBytes}");
        }
        Replay(WildsReason.MagicUnavailable, 21739, 4286123, null);
        Replay(WildsReason.WrongCategory, 3649, 521351, 1234);
        var reused = new WildsStage(101);
        trace.Snapshot(reused, [1], WildsReason.Empty);
        trace.Candidate(reused, 1, WildsReason.MagicUnavailable);
        trace.Take();
        trace.Candidate(reused, 1, WildsReason.MagicUnavailable);
        clock.Advance(TimeSpan.FromTicks(1));
        trace.Candidate(reused, 1, WildsReason.MagicUnavailable);
        trace.Candidate(reused, 1, WildsReason.WrongCategory, 0);
        trace.Snapshot(reused, [], WildsReason.Empty);
        trace.Snapshot(reused, [1], WildsReason.Empty);
        trace.Candidate(reused, 1, WildsReason.WrongCategory, 0);
        trace.Candidate(reused, 1, WildsReason.Accepted, 0);
        var changes = trace.Take(true).Where(r => r.Step == WildsStep.Candidate).ToArray();
        Check(changes.Length == 4 && changes[0].Count == 2 && changes[0].Entity == changes[1].Entity &&
            changes[1].Entity != changes[2].Entity && changes[2].Entity == changes[3].Entity &&
            changes.Select(EventCsv.Format).Select(EventCsv.Expand).SequenceEqual(changes.Select(PerformanceLog.FormatEvent)),
            "pending range, reason change, slot reuse and acceptance round trip in order");
    }

    private static void CheckWildsRecording(string folder)
    {
        if (Environment.GetEnvironmentVariable("HUNTERPIE_CANDIDATE_REPLAY") == "1")
            ReplayCandidateLoad(folder);
        CheckStableCandidates();
        CheckCandidateFiles(folder);
        Check(WildsTrace.Current == null, "Wilds trace dormant before Debug");
        var clock = new RecordingClock();
        var log = new PerformanceLog(clock, folder: folder,
            limits: RecordingLimits.Default with { SegmentBytes = 460 });
        string idleStatus = log.Status;
        string path = StartRecording(log);
        var trace = WildsTrace.Current;
        var stage = new WildsStage(7);
        const int slot = 987654321;
        trace.Snapshot(stage, [], WildsReason.Empty);
        trace.Snapshot(stage, [slot], WildsReason.PayloadUnavailable);
        for (int i = 0; i < 10000; i++)
        {
            trace.Candidate(stage, slot, WildsReason.MissingBasicData);
            clock.Advance(TimeSpan.FromTicks(1000));
        }
        trace.Candidate(stage, slot, WildsReason.Accepted, 42);
        var entity = new WildsEntity(stage, 42);
        trace.Publish(entity, slot, false);
        trace.Health(entity, 0, 0);
        trace.TargetState(entity, Target.None, true);
        WildsWidgetProbe.Present(trace, entity, false, false, false, true, false, true, WildsReason.WidgetVisible);
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Health(entity, 100, 100);
        trace.Observe(entity, WildsStep.Initialization, WildsReason.Initialized);
        trace.Spawn(entity, false);
        trace.TargetState(entity, Target.Self, true);
        WildsWidgetProbe.Present(trace, entity, true, true, true, true, false, true, WildsReason.WidgetVisible);
        trace.TargetState(entity, Target.Another, true);
        WildsWidgetProbe.Present(trace, entity, false, true, true, true, false, true, WildsReason.WidgetVisible);
        WildsWidgetProbe.Present(trace, entity, false, false, true, false, true, true, WildsReason.WidgetVisible);
        WildsWidgetProbe.Present(trace, entity, false, false, true, false, false, false, WildsReason.WidgetVisible);
        stage = new WildsStage(7);
        trace.Snapshot(stage, [slot], WildsReason.PayloadUnavailable);
        trace.Candidate(stage, slot, WildsReason.Accepted, 42);
        trace.Publish(new WildsEntity(stage, 42), slot, true);
        StopTwice(log);
        Check(WildsTrace.Current == null, "Stop disconnects the Wilds event source");
        trace.Terminal(entity, true, true);
        Check(trace.Take() == null, "stale game callbacks cannot append after Stop");
        var text = Reassemble(path, "events");
        var rows = text.Select(line => line.Split(',')).ToArray();
        Check(rows.All(row => row.Length == 9 && row[0].EndsWith("Z") && row[1].EndsWith("Z") &&
            row[2] == "7" && row[5] is "" or "42" && Enum.IsDefined(Enum.Parse<WildsStep>(row[6])) &&
            Enum.IsDefined(Enum.Parse<WildsReason>(row[7]))) && !text.Any(line => line.Contains(slot.ToString())),
            "Wilds CSV contains UTC, scoped numeric IDs and fixed codes only");
        var repeat = rows.Single(row => row[7] == "MissingBasicData");
        Check(repeat[8] == "10000" && repeat[0] != repeat[1] && repeat[4] == rows.Single(r => r[7] == "Published")[4],
            "identical candidates collapse with time range and stable entity key");
        Check(rows.Where(row => row[6] == "Bar").Select(row => row[7]).SequenceEqual(new[]
            { "TargetOnly", "BarVisible", "OtherSelected", "CompactList", "BarDisabled" }) &&
            rows.Where(row => row[6] == "Target").Select(row => row[7]).SequenceEqual(new[]
            { "TargetNone", "TargetSelf", "TargetOther" }), "initial missing bar, recovery and target changes");
        Check(rows[^1][7] == "Retained" && rows[^1][3] == "2" && rows[^1][4] != repeat[4],
            "same stage number and monster ID get a new scoped key");
        Until(() => log.Status == idleStatus, "dispatcher finishes Wilds recording");
        string idle = StartRecording(log);
        StopTwice(log);
        Check(!File.Exists(Path.ChangeExtension(idle, "events.csv")) && WildsTrace.Current == null,
            "no empty event file or stale subscriptions");
        clock.Advance(TimeSpan.FromDays(8));
        Fixture(folder, clock);
        Check(!File.Exists(Path.ChangeExtension(path, "events.csv")), "event segments share session expiration");
    }
}
