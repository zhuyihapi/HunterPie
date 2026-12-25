using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Events;
using HunterPie.UI.Overlay.Service;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Damage.ViewModels;
using System.Reflection;
using System.Threading.Tasks;
using HunterPie.UI.Overlay.Widgets.Damage.Controllers;
using LiveCharts;
using LiveCharts.Wpf;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

internal static partial class Program
{
    private class DamageGame : DispatchProxy
    {
        public readonly Dictionary<string, Delegate> Handlers = new();
        public IPlayer Player;
        public IQuest Quest;
        public IParty Party;
        public IPartyMember[] Members = [];
        public Exception MembersError;
        public int Active => Handlers.Values.Sum(handler => handler?.GetInvocationList().Length ?? 0);

        protected override object Invoke(MethodInfo method, object[] args)
        {
            string name = method.Name;
            if (name == "get_Player") return Player;
            if (name == "get_Quest") return Quest;
            if (name == "get_TimeElapsed") return 0f;
            if (name == "get_Party") return Party;
            if (name == "get_Members") return MembersError == null ? Members : throw MembersError;
            if (name == "get_InHuntingZone") return true;
            if (name.StartsWith("get_")) return 0d;
            string key = name.Split('_')[1];
            Handlers.TryGetValue(key, out var current);
            Handlers[key] = name.StartsWith("add_")
                ? Delegate.Combine(current, (Delegate)args[0])
                : Delegate.Remove(current, (Delegate)args[0]);
            return null;
        }
    }

    private static void CheckDamageController()
    {
        int subscriptions = 0;
        object Track(string name)
        {
            subscriptions += name.StartsWith("add_") ? 1 : -1;
            return null;
        }
        var status = DispatchProxy.Create<IPlayerStatus, DamageGame>();
        var statusEvents = (DamageGame)status;
        IPartyMember Member(string label, IPlayerStatus state) => GameStub.Create<IPartyMember>(name => name switch
        {
            "get_Name" => label,
            "get_Status" => state,
            "get_Damage" => 120,
            "get_Type" => MemberType.Player,
            "get_Weapon" => default(Weapon),
            "get_IsMyself" => true,
            "get_MasterRank" or "get_Slot" => 0,
            _ => Track(name)
        });
        var member = Member("A", status);
        var otherStatus = DispatchProxy.Create<IPlayerStatus, DamageGame>();
        var otherEvents = (DamageGame)otherStatus;
        var replacement = Member("B", otherStatus);
        int Active() => subscriptions + statusEvents.Active + otherEvents.Active;
        var party = DispatchProxy.Create<IParty, DamageGame>();
        var partyEvents = (DamageGame)party;
        partyEvents.Members = [member];
        var game = DispatchProxy.Create<IGame, DamageGame>();
        var events = (DamageGame)game;
        events.Player = DispatchProxy.Create<IPlayer, DamageGame>();
        var playerEvents = (DamageGame)events.Player;
        playerEvents.Party = party;
        events.Quest = GameStub.Create<IQuest>(n => n.StartsWith("get_") ? 0 : Track(n));
        var context = GameStub.Create<IContext>(_ => game);
        var config = new DamageMeterWidgetConfig();
        var model = new MeterViewModelV2(config);
        var widget = new WidgetContext(model, new(), new(), GameStub.Create<IOverlayState>(_ => false));
        var changed = typeof(HunterPie.Core.Architecture.Bindable).GetField("PropertyChanged",
            BindingFlags.NonPublic | BindingFlags.Instance);
        int ConfigListeners(object setting) => ((Delegate)changed.GetValue(setting))?.GetInvocationList().Length ?? 0;
        int sampling = ConfigListeners(config.PlotSamplingInSeconds);
        int selection = ConfigListeners(config.ShowOnlySelf);
        partyEvents.MembersError = new InvalidOperationException("initial party read failed");
        try
        {
            _ = new DamageMeterControllerV2(context, model, widget, config);
            throw new InvalidOperationException("failed party read was swallowed");
        }
        catch (InvalidOperationException error) when (error == partyEvents.MembersError)
        {
            partyEvents.MembersError = null;
        }
        Check(events.Active + playerEvents.Active + partyEvents.Active + Active() == 0 &&
            ConfigListeners(config.PlotSamplingInSeconds) == sampling &&
            ConfigListeners(config.ShowOnlySelf) == selection, "failed damage attachment restores all listener counts");

        int posted = 0;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        void OnPosted(object sender, System.Windows.Threading.DispatcherHookEventArgs args)
        {
            if (dispatcher.CheckAccess())
                posted++;
        }
        dispatcher.Hooks.OperationPosted += OnPosted;
        try
        {
            config.PlotSamplingInSeconds.Current++;
            config.ShowOnlySelf.Value = true;
        }
        finally
        {
            dispatcher.Hooks.OperationPosted -= OnPosted;
        }
        Check(posted == 0, "later settings changes queue no work for failed damage controller");
        config.PlotSamplingInSeconds.Current--;
        config.ShowOnlySelf.Value = false;

        var controller = new DamageMeterControllerV2(context, model, widget, config);
        for (int hunt = 0; hunt < 2; hunt++)
        {
            events.Handlers["OnQuestStart"].DynamicInvoke(game, events.Quest);
            Pump(10);
            model = (MeterViewModelV2)widget.ViewModel;
            Check(Active() == 6 && model.Series.Count == 1, "one member and quest handler set");
            var tick = (EventHandler<TimeElapsedChangeEventArgs>)events.Handlers["OnTimeElapsedChange"];
            int second = 1;
            foreach (var (strategy, expected) in new[]
            {
                (DamagePlotStrategy.TotalDamage, 120),
                (DamagePlotStrategy.DamagePerSecond, 40),
                (DamagePlotStrategy.MovingAverageDamagePerSecond, 0)
            })
            {
                config.DamagePlotStrategy.Value = strategy;
                config.ShouldShowPlots.Value = !config.ShouldShowPlots.Value;
                for (int i = 0; i < 10; i++) config.ShowOnlySelf.Value = !config.ShowOnlySelf.Value;
                second++;
                tick(game, new(false, second - 0.1f));
                tick(game, new(false, second));
                Pump(10);
                var values = (ChartValues<Point>)model.Series[0].Values;
                Check(values[^1] == new Point(second, expected) &&
                    model.Players.Single().DPS == 120d / second && Active() == 6,
                    "selection preserves time, totals and DPS");
            }
            var oldAffinity = statusEvents.Handlers["AffinityChanged"];
            partyEvents.Members = [replacement];
            partyEvents.Handlers["OnMemberLeave"].DynamicInvoke(party, member);
            partyEvents.Handlers["OnMemberJoin"].DynamicInvoke(party, replacement);
            Pump(10);
            Check(statusEvents.Active == 0 && otherEvents.Active == 3 && Active() == 6 &&
                model.Players.Single().Name == "B" && model.Series.Single().Values.Count == 0,
                "same-slot replacement starts with empty history and new subscriptions");
            oldAffinity.DynamicInvoke(status, new SimpleValueChangeEventArgs<double>(0, 50));
            Check(model.Players.Single().Affinity == 0, "late previous status cannot affect replacement");
            otherEvents.Handlers["AffinityChanged"].DynamicInvoke(otherStatus, new SimpleValueChangeEventArgs<double>(0, 25));
            Check(model.Players.Single().Affinity == 25, "new member receives status");
            partyEvents.Members = [member];
            events.Handlers["OnQuestEnd"].DynamicInvoke(game, new QuestEndEventArgs(events.Quest, default, second));
            Pump(10);
            Check(Active() == 0, "quest end releases member, status and quest handlers");
        }
        var quest = events.Quest;
        events.Quest = null;
        void QueueOldWork()
        {
            var start = events.Handlers["OnQuestStart"];
            var stage = playerEvents.Handlers["OnStageUpdate"];
            var join = partyEvents.Handlers["OnMemberJoin"];
            Task.Run(() =>
            {
                start.DynamicInvoke(game, quest);
                stage.DynamicInvoke(events.Player, EventArgs.Empty);
                join.DynamicInvoke(party, replacement);
            }).GetAwaiter().GetResult();
        }

        QueueOldWork();
        controller.UnhookEvents();
        Pump(10);
        Check(Active() == 0 && events.Active + playerEvents.Active + partyEvents.Active == 0 &&
            widget.ViewModel == model, "queued quest, stage and join cannot reattach after unload");

        controller.HookEvents();
        var lateStart = events.Handlers["OnQuestStart"];
        QueueOldWork();
        Task.Run(controller.UnhookEvents).GetAwaiter().GetResult();
        partyEvents.Members = [];
        widget.ViewModel = new MeterViewModelV2(config);
        var sentinel = widget.ViewModel;
        controller.HookEvents();
        lateStart.DynamicInvoke(game, quest);
        Pump(10);
        Check(widget.ViewModel == sentinel && Active() == 0 && partyEvents.Active == 2,
            "worker unload and immediate rehook reject queued and late old callbacks");
        partyEvents.Handlers["OnMemberJoin"].DynamicInvoke(party, replacement);
        Pump(10);
        Check(Active() == 5, "current attachment still handles joins exactly once");
        controller.UnhookEvents();
        Pump(10);
        Check(Active() == 0 && events.Active + playerEvents.Active + partyEvents.Active == 0,
            "replacement teardown releases all handlers");
    }

    private static void CheckDamagePlots()
    {
        CheckDamageController();
        var series = new SeriesCollection();
        var chart = new CartesianChart { Series = series, DisableAnimations = true, Hoverable = false };
        chart.Measure(new Size(400, 120));
        chart.Arrange(new Rect(0, 0, 400, 120));
        for (int hunt = 0; hunt < 2; hunt++)
        {
            var line = new LineSeries { PointGeometry = null, LineSmoothness = 0 };
            var plot = new DamagePlot(line);
            series.Add(line);
            var samples = new List<Point>();
            for (int i = 0; i <= 1800; i++)
            {
                var sample = new Point(i * 0.5, i == 490 ? 5000 : (i * 37 + hunt) % 101);
                samples.Add(sample);
                plot.Append(sample, double.PositiveInfinity);
                if (plot.Count != samples.Count || plot.Values.Count > 258 ||
                    plot.Values[0] != samples[0] || plot.Values[^1] != sample ||
                    plot.Maximum != samples.Max(p => p.Y) || plot.Maximum != plot.Values.Max(p => p.Y))
                    throw new InvalidOperationException($"Unexpected damage series at sample {i}");

                if (i < 256 && !plot.Values.SequenceEqual(samples))
                    throw new InvalidOperationException("Short history lost samples");
                if (i % 100 == 0)
                {
                    chart.Visibility = i % 200 == 0 ? Visibility.Visible : Visibility.Collapsed;
                    line.Visibility = i % 300 == 0 ? Visibility.Collapsed : Visibility.Visible;
                }
            }

            chart.Visibility = line.Visibility = Visibility.Visible;
            chart.Update(false, true);
            var mapped = plot.Values.GetPoints(line).Select(p => new Point(p.X, p.Y)).ToArray();
            Check(mapped.SequenceEqual(plot.Values) && mapped.SequenceEqual(mapped.OrderBy(p => p.X)) &&
                mapped.All(samples.Contains), "LiveCharts maps original damage samples in time order");
            foreach (var bucket in samples.Skip(1).Chunk(16))
            {
                if (!mapped.Contains(bucket.MinBy(p => p.Y)) || !mapped.Contains(bucket.MaxBy(p => p.Y)))
                    throw new InvalidOperationException("Missing bucket extremum");
            }

            for (int i = 1801; i < 2400; i++)
            {
                var point = new Point(i * 0.5, i % 103);
                samples.Add(point);
                plot.Append(point, 10);
                var expected = samples.TakeLast(21).ToArray();
                if (plot.Count != 21 || !plot.Values.SequenceEqual(expected) || plot.Maximum != expected.Max(p => p.Y))
                    throw new InvalidOperationException("Rolling chart differs from exact history");
            }
            chart.Update(false, true);
            Check(plot.Values.GetPoints(line).Count() == 21, "rolling window includes both boundary samples");
            series.Remove(line);
            var replacement = new LineSeries();
            var fresh = new DamagePlot(replacement);
            series.Add(replacement);
            fresh.Append(new Point(1200, 7), double.PositiveInfinity);
            chart.Update(false, true);
            Check(fresh.Count == 1 && fresh.Maximum == 7, "replacement starts independent history");
            series.Clear();
            chart.Update(false, true);
        }
    }
}
