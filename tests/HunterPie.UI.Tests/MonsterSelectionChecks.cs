using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Localization;
using HunterPie.DI;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Architecture.Events;
using HunterPie.Integrations.Datasources.Common.Entity.Enemy;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Events;
using HunterPie.Core.Game.Services.Monster;
using HunterPie.UI.Controls.Progress;
using HunterPie.UI.Overlay.Widgets.Monster;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using HunterPie.UI.Overlay.Widgets.Monster.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private class WidgetSource : DispatchProxy
    {
        public readonly Dictionary<string, Delegate> Events = new();
        public readonly Dictionary<string, object> Values = new();
        public int Inferences;
        public Action HealthRead;
        public SmartEvent<IMonsterPart> PartFound;

        protected override object Invoke(MethodInfo method, object[] args)
        {
            string name = method.Name;
            if (name == "get_Health")
                HealthRead?.Invoke();
            if (PartFound != null && name is "add_OnNewPartFound" or "remove_OnNewPartFound")
            {
                var listener = (EventHandler<IMonsterPart>)args[0];
                if (name.StartsWith("add_"))
                    PartFound.Hook(listener);
                else
                    PartFound.Unhook(listener);
                return null;
            }
            if (name.StartsWith("add_") || name.StartsWith("remove_"))
            {
                string key = name[(name.IndexOf('_') + 1)..];
                Events.TryGetValue(key, out var old);
                Events[key] = name.StartsWith("add_") ? Delegate.Combine(old, (Delegate)args[0])
                    : Delegate.Remove(old, (Delegate)args[0]);
                return null;
            }
            if (name == "Infer")
                Inferences++;
            if (Values.TryGetValue(name, out var value))
                return value;
            return method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }

    private static WeakReference[] CheckDetailRows(Window window, MonstersView view)
    {
        var config = new MonsterWidgetConfig();
        config.AutoHideParts.Value = false;
        config.AutomaticallyHideAilments.Value = false;
        config.IsCompactModeEnabled.Value = true;
        var model = new MonstersViewModel(config);
        view.DataContext = model;
        var bar = ((Grid)view.Content).Children.OfType<BossMonsterView>().Single();
        using var first = new MonsterPartViewModel(config) { Type = PartType.Breakable,
            IsKnownPart = true, IsEnabled = true, Name = "First", MaxHealth = 80, Health = 75 };
        using var second = new MonsterPartViewModel(config) { Type = PartType.Breakable,
            IsKnownPart = true, IsEnabled = true, Name = "Second", MaxHealth = 90, Health = 0, IsPartBroken = true };
        using var status = new MonsterAilmentViewModel(config) { Name = "Status", MaxBuildup = 100, Buildup = 20 };
        var a = new BossMonsterViewModel(config) { IsAlive = true, TargetType = Target.Self, MaxHealth = 100, Health = 80 };
        var b = new BossMonsterViewModel(config) { IsAlive = true, TargetType = Target.Self, MaxHealth = 200, Health = 30 };
        a.Parts.Add(first);
        a.Ailments.Add(status);
        b.Parts.Add(second);
        model.Monster = a;
        window.UpdateLayout();
        var part = Find<BossMonsterBreakablePartView>(bar);
        var gauge = ((Grid)part.Content).Children.OfType<Gauge>().Single(g => Grid.GetRow(g) == 2);
        var ailment = Find<BossMonsterAilmentView>(bar);
        var broken = Find<HunterPie.UI.Controls.Display.Conditional>(part);
        Check(gauge.Current == 75 && !broken.Condition && ailment.DataContext == status, "initial part and status");
        model.Monster = b;
        window.UpdateLayout();
        Check(Find<BossMonsterBreakablePartView>(bar) == part && part.DataContext == second &&
            gauge.Current == 0 && gauge.Max == 90 && broken.Condition && Find<BossMonsterAilmentView>(bar) == null,
            "reuse clears previous part health and removes missing status");
        Check(bar.HealthGauge.Current == 30 && bar.HealthGauge.Max == 200 &&
            bar.HealthGauge.AnimatedCurrent == 30, "no previous target health in animated fill");
        first.Health = 18;
        a.Parts.Clear();
        window.UpdateLayout();
        Check(gauge.Current == 0 && part.DataContext == second, "old collection and row detached");
        second.Type = PartType.Severable;
        window.UpdateLayout();
        Check(Find<BossMonsterSeverablePartView>(bar)?.DataContext == second, "live part type change");
        var row = Find<BossMonsterSeverablePartView>(bar);
        window.Hide();
        b.Parts.Clear();
        b.Parts.Add(first);
        Check(row.DataContext != second && row.DataContext != first, "hidden bar ignores collection changes");
        window.Show();
        window.UpdateLayout();
        Check(Find<BossMonsterBreakablePartView>(bar)?.DataContext == first, "show reconciles hidden changes");
        model.Monster = null;
        window.UpdateLayout();
        var panels = ((Grid)bar.Content).Children.OfType<WrapPanel>().Single().Children.OfType<MonsterDetailPanel>();
        Check(panels.Count() == 2 && panels.All(panel => panel.Rows == null &&
            panel.Items.OfType<ContentPresenter>().All(c => c.Content == null)),
            "compact mode clears detail sources");
        model.Monster = a;
        window.UpdateLayout();
        Check(Find<BossMonsterAilmentView>(bar)?.DataContext == status &&
            Find<BossMonsterBreakablePartView>(bar) == null, "return rebuilds only missing rows");
        model.Monster = null;
        return [new(a), new(b), new(first), new(second), new(status)];
    }

    private static void AddWidgetResources()
    {
        var resources = Application.Current.Resources.MergedDictionaries;
        foreach (string resource in new[] { "Colors/Scheme", "Icons", "Icons/General", "Themes/Base", "Styles" })
            resources.Add(new ResourceDictionary { Source = new Uri(
                $"pack://application:,,,/HunterPie.UI;component/Resources/{resource}.xaml") });
    }

    private static void CheckMonsterSelection()
    {
        static WidgetSource Source(object item) => (WidgetSource)item;
        static IMonster Monster(float hp)
        {
            var item = DispatchProxy.Create<IMonster, WidgetSource>();
            var values = Source(item).Values;
            values["get_Health"] = hp;
            values["get_MaxHealth"] = 100f;
            values["get_Target"] = Target.Self;
            values["get_Id"] = -1;
            values["get_Types"] = Array.Empty<string>();
            values["get_Weaknesses"] = Array.Empty<Element>();
            values["get_Parts"] = Array.Empty<IMonsterPart>();
            values["get_Ailments"] = Array.Empty<IMonsterAilment>();
            values["get_Enrage"] = DispatchProxy.Create<IMonsterAilment, WidgetSource>();
            return item;
        }

        var game = DispatchProxy.Create<IGame, WidgetSource>();
        var service = DispatchProxy.Create<ITargetDetectionService, WidgetSource>();
        var context = GameStub.Create<IContext>(_ => game);
        var first = Monster(0);
        var roster = new List<IMonster> { first };
        Source(game).Values["get_Monsters"] = roster;
        var config = new MonsterWidgetConfig();
        config.IsTargetingEnabled.Value = true;
        config.TargetMode.Value = TargetModeType.LockOn;
        config.IsCompactModeEnabled.Value = true;
        config.ShowOnlyTarget.Value = false;
        config.IsHealthBarEnabled.Value = true;
        var model = new MonstersViewModel(config);
        var parent = new MonsterWidgetContextHandler(context, service, model, config);
        void Raise(object source, string name, object data) => Source(source).Events[name]?.DynamicInvoke(source, data);
        void Health(IMonster m, float value)
        {
            Source(m).Values["get_Health"] = value;
            Raise(m, "OnHealthChange", EventArgs.Empty);
        }
        void Lock(IMonster m, Target target)
        {
            Source(m).Values["get_Target"] = target;
            Raise(m, "OnTargetChange", new MonsterTargetEventArgs(m));
        }
        void Spawn(IMonster m)
        {
            lock (roster)
                roster.Add(m);
            Raise(game, "OnMonsterSpawn", m);
        }
        void Remove(IMonster m)
        {
            lock (roster)
                roster.Remove(m);
            Raise(game, "OnMonsterDespawn", m);
        }

        var resources = Application.Current.Resources.MergedDictionaries;
        int initial = resources.Count;
        var window = new Window { Width = 650, Height = 300, ShowInTaskbar = false };
        try
        {
            var localization = GameStub.Create<ILocalizationRepository>(_ => false);
            DependencyContainer.SetRegistry(GameStub.Create<IDependencyRegistry>(_ => localization));
            AddWidgetResources();
            if (Environment.GetEnvironmentVariable("HUNTERPIE_BAR_REPLAY") == "1")
            {
                parent.UnhookEvents();
                ReplayBars(window, config);
                return;
            }
            if (Environment.GetEnvironmentVariable("HUNTERPIE_HUD_REPLAY") == null)
                CheckTopmost(model);
            var view = new MonstersView { DataContext = model };
            window.Content = view;
            window.Show();
            bool FullBar()
            {
                Pump(30);
                window.UpdateLayout();
                var selected = ((Grid)view.Content).Children.OfType<BossMonsterView>().Single();
                var bar = ((Grid)selected.Content).Children.OfType<Gauge>().Single(g => Grid.GetRow(g) == 1);
                return bar.IsVisible && bar.ActualWidth > 0 && bar.ActualHeight > 0;
            }
            Check(!FullBar() && model.Monster == null, "zero HP starts without a selected full bar");
            Task.Run(() => Health(first, 100)).GetAwaiter().GetResult();
            Check(FullBar() && model.Monster == model.Monsters.Single(), "delayed HP selects compact full bar");
            int before = Source(service).Inferences;
            Health(first, 90);
            Health(first, 80);
            Pump(20);
            Check(Source(service).Inferences == before, "positive HP changes skip selection scans");
            config.ShowOnlyTarget.Value = true;
            Check(FullBar(), "target-only retains live full bar");
            if (int.TryParse(Environment.GetEnvironmentVariable("HUNTERPIE_HUD_REPLAY"), out int run))
            {
                ReplayHud(window, i =>
                {
                    Lock(first, i % 8 == 0 ? Target.None : Target.Self);
                    Health(first, 100 - (i & 31));
                }, () => ((Grid)view.Content).Children.OfType<BossMonsterView>().Single().HealthGauge, run);
                return;
            }
            Health(first, 0);
            Check(!FullBar() && model.Monster == null, "zero HP clears selection without a target change");
            Health(first, 80);
            Check(FullBar(), "positive HP recovers before terminal notification");
            Lock(first, Target.None);
            Check(!FullBar() && model.Monster == null, "unlock hides full bar");
            Lock(first, Target.Self);
            var second = Monster(90);
            Spawn(second);
            Check(!FullBar() && model.Monster == null, "two eligible targets are ambiguous");
            Lock(first, Target.Another);
            Check(FullBar() && model.Monster == model.Monsters.Last(), "explicit switch selects second target");
            Lock(first, Target.Self);
            Task.Run(() => Remove(second)).GetAwaiter().GetResult();
            Check(FullBar() && model.Monster == model.Monsters.Single(), "despawn recomputes remaining unique match");
            config.IsCompactModeEnabled.Value = false;
            config.ShowOnlyTarget.Value = false;
            Check(FullBar(), "noncompact selection shows full bar");
            Raise(first, "OnDeath", EventArgs.Empty);
            Health(first, 99);
            Check(!FullBar() && model.Monster == null && !model.Monsters.Single().IsAlive, "stale HP cannot revive dead monster");
            var listBar = Find<BossMonsterView>(((Grid)view.Content).Children[0]);
            Check(listBar != null && !Find<Gauge>(listBar).IsVisible, "dead entry also hides the noncompact list gauge");
            parent.UnhookEvents();
            parent.HookEvents();
            Check(!FullBar() && !model.Monsters.Single().IsAlive, "death survives rebinding with stale positive HP");
            Remove(first);
            var replacement = Monster(100);
            Spawn(replacement);
            Check(FullBar(), "new entity in reused slot is eligible");
            var late = Source(replacement).Events["OnTargetChange"];
            var oldSpawn = Source(game).Events["OnMonsterSpawn"];
            Task.Run(() => oldSpawn.DynamicInvoke(game, first)).GetAwaiter().GetResult();
            parent.UnhookEvents();
            Check(model.Monster == null && model.Monsters.Count == 0 &&
                Source(replacement).Events.Values.All(d => d == null), "detach releases selection and subscriptions");
            parent.HookEvents();
            late.DynamicInvoke(replacement, new MonsterTargetEventArgs(replacement));
            oldSpawn.DynamicInvoke(game, first);
            Check(FullBar() && model.Monsters.Count == 1, "queued and late callbacks cannot cross reattachment");
            var previous = model.Monster;
            Task.Run(parent.UnhookEvents).WaitAsync(Watchdog).GetAwaiter().GetResult();
            parent.HookEvents();
            Check(FullBar() && model.Monster != previous && model.Monsters.Count == 1 &&
                Source(replacement).Events["OnTargetChange"].GetInvocationList().Length == 1,
                "worker detach cannot clear a newer binding or duplicate subscriptions");
            Raise(replacement, "OnCapture", EventArgs.Empty);
            Check(!FullBar(), "capture hides a positive-health target");
            Health(replacement, 99);
            parent.UnhookEvents();
            parent.HookEvents();
            Check(!FullBar() && !model.Monsters.Single().IsAlive, "capture survives rebinding before removal");
            Remove(replacement);
            Spawn(Monster(100));
            Check(FullBar(), "selected before removal");
            Remove(roster.Single());
            Check(!FullBar() && model.Monster == null, "removal hides full bar");

            var captured = Monster(95);
            MonsterLifetime.For(captured).End();
            Spawn(captured);
            Check(!FullBar() && model.Monster == null, "terminal signal predating first binding suppresses selection");
            Remove(captured);

            var interrupted = Monster(100);
            int reads = 0;
            Source(interrupted).HealthRead = () =>
            {
                if (++reads == 2)
                    Task.Run(() => Raise(interrupted, "OnCapture", EventArgs.Empty))
                        .WaitAsync(Watchdog).GetAwaiter().GetResult();
            };
            Spawn(interrupted);
            Check(reads >= 2 && !FullBar() && model.Monster == null && !model.Monsters.Single().IsAlive,
                "capture during initial eligibility read wins over positive HP");
            Health(interrupted, 99);
            Check(!FullBar() && model.Monster == null && !model.Monsters.Single().IsAlive,
                "post-capture HP cannot restore the gauge");
            Remove(interrupted);

            using var parts = new SmartEvent<IMonsterPart>();
            var live = Monster(85);
            Source(live).PartFound = parts;
            Spawn(live);
            var child = (MonsterContextHandler)model.Monsters.Single();
            Check(parts.References.Count == 1, "part listener installed");
            // Keep the dispatcher unpumped. A synchronous Send from inside
            // SmartEvent would hold the monitor and block detach indefinitely.
            var part = DispatchProxy.Create<IMonsterPart, WidgetSource>();
            var publish = Task.Run(() => parts.Invoke(live, part));
            if (!publish.Wait(Watchdog))
            {
                Pump(50);
                throw new TimeoutException("Part publication waited for the UI dispatcher");
            }
            parent.UnhookEvents();
            Pump(30);
            Check(parts.References.Count == 0 && child.Parts.Count == 0 && child.Ailments.Count == 0,
                "detach releases SmartEvent and ignores queued parts and ailments");

            void ReplaceDuringRead(IMonster old, IMonster next)
            {
                Source(old).HealthRead = () =>
                {
                    Source(old).HealthRead = null;
                    Task.Run(() =>
                    {
                        Spawn(next);
                        Remove(old);
                    }).WaitAsync(Watchdog).GetAwaiter().GetResult();
                };
            }

            var next = Monster(70);
            ReplaceDuringRead(live, next);
            parent = new MonsterWidgetContextHandler(context, service, model, config);
            Check(FullBar() && ((MonsterContextHandler)model.Monsters.Single()).Context == next &&
                parts.References.Count == 0, "spawn and removal during initial attachment reconcile by instance");
            parent.UnhookEvents();
            var last = Monster(65);
            ReplaceDuringRead(next, last);
            parent.HookEvents();
            Check(FullBar() && ((MonsterContextHandler)model.Monsters.Single()).Context == last &&
                Source(last).Events["OnTargetChange"].GetInvocationList().Length == 1,
                "concurrent reattachment leaves one binding per live monster");

            parent.UnhookEvents();
            var broken = Monster(50);
            roster.Add(broken);
            Source(broken).HealthRead = () => throw new InvalidOperationException("fixture read failure");
            try
            {
                parent.HookEvents();
                throw new InvalidOperationException("Expected attachment failure");
            }
            catch (InvalidOperationException ex) when (ex.Message == "fixture read failure") { }
            Pump(30);
            Check(model.Monster == null && model.Monsters.Count == 0 &&
                new[] { game, (object)service, last, broken }.All(item => Source(item).Events.Values.All(d => d == null)),
                "failed attachment releases parent, completed children and partially built child");
            roster.Remove(broken);
            parent.HookEvents();
            Check(FullBar(), "clean retry after attachment failure");
            parent.UnhookEvents();
            var retired = CheckDetailRows(window, view);
            // Keep the widget alive while WPF drains binding work and releases
            // the last target. Detached rows must not own the previous models.
            for (int i = 0; i < 3 && retired.Any(item => item.IsAlive); i++)
            {
                Pump(30);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Check(retired.All(item => !item.IsAlive), "reused controls release targets, parts and statuses");
        }
        finally
        {
            parent.UnhookEvents();
            window.Close();
            DependencyContainer.SetRegistry(null);
            while (resources.Count > initial)
                resources.RemoveAt(resources.Count - 1);
        }
    }
}
