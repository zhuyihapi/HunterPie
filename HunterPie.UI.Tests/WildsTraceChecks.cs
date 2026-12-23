using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Game.Enums;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Diagnostics;
using HunterPie.UI.Overlay.Service;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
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
            probe.Attach(null, null);
            content.Visibility = Visibility.Hidden;
            model.Config.ShowOnlyTarget.Value = true;
            Check(trace.Take() == null, "detached widget no longer observes WPF or settings changes");
        }
        finally
        {
            probe.Attach(null, null);
            window.Close();
        }
    }

    private static void CheckWildsRecording(string folder)
    {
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
