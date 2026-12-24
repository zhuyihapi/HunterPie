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

        protected override object Invoke(MethodInfo method, object[] args)
        {
            string name = method.Name;
            if (name == "get_Player") return Player;
            if (name == "get_Quest") return Quest;
            if (name == "get_TimeElapsed") return 0f;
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
        var status = GameStub.Create<IPlayerStatus>(name => name.StartsWith("get_") ? 0d : Track(name));
        var member = GameStub.Create<IPartyMember>(name => name switch
        {
            "get_Name" => "A",
            "get_Status" => status,
            "get_Damage" => 120,
            "get_Type" => MemberType.Player,
            "get_Weapon" => default(Weapon),
            "get_IsMyself" => true,
            "get_MasterRank" or "get_Slot" => 0,
            _ => Track(name)
        });
        var party = GameStub.Create<IParty>(n => n == "get_Members" ? new[] { member } : null);
        var game = DispatchProxy.Create<IGame, DamageGame>();
        var events = (DamageGame)game;
        events.Player = GameStub.Create<IPlayer>(n => n switch
        {
            "get_Party" => party,
            "get_InHuntingZone" => true,
            _ => null
        });
        events.Quest = GameStub.Create<IQuest>(n => n.StartsWith("get_") ? 0 : Track(n));
        var context = GameStub.Create<IContext>(_ => game);
        var config = new DamageMeterWidgetConfig();
        var model = new MeterViewModelV2(config);
        var widget = new WidgetContext(model, new(), new(), GameStub.Create<IOverlayState>(_ => false));
        var controller = new DamageMeterControllerV2(context, model, widget, config);
        for (int hunt = 0; hunt < 2; hunt++)
        {
            events.Handlers["OnQuestStart"].DynamicInvoke(game, events.Quest);
            Pump(10);
            model = (MeterViewModelV2)widget.ViewModel;
            Check(subscriptions == 6 && model.Series.Count == 1, "one member and quest handler set");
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
                    model.Players.Single().DPS == 120d / second && subscriptions == 6,
                    "selection preserves time, totals and DPS");
            }
            events.Handlers["OnQuestEnd"].DynamicInvoke(game, new QuestEndEventArgs(events.Quest, default, second));
            Pump(10);
            Check(subscriptions == 0, "quest end releases member, status and quest handlers");
        }
        controller.UnhookEvents();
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
