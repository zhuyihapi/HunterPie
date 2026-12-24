using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Extensions;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Services.Monster;
using HunterPie.Core.Game.Services.Monster.Events;
using HunterPie.UI.Overlay.Widgets.Monster.Adapters;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;

namespace HunterPie.UI.Overlay.Widgets.Monster;

public class MonsterWidgetContextHandler : IContextHandler
{
    private readonly MonstersViewModel _viewModel;
    private readonly IContext _context;
    private readonly MonsterWidgetConfig _config;
    private readonly ITargetDetectionService _targetDetectionService;

    public MonsterWidgetContextHandler(
        IContext context,
        ITargetDetectionService targetDetectionService,
        MonstersViewModel viewModel,
        MonsterWidgetConfig config)
    {
        _config = config;
        _viewModel = viewModel;
        _context = context;
        _targetDetectionService = targetDetectionService;

        HookEvents();
    }

    private Action _detach;
    private object _attachment;

    public void HookEvents()
    {
        var attachment = new object();
        if (Interlocked.CompareExchange(ref _attachment, attachment, null) != null)
            return;
        if (_viewModel.UIThread.CheckAccess())
            Attach(attachment);
        else
            _viewModel.UIThread.BeginInvoke(() => Attach(attachment));
    }

    private void Attach(object attachment)
    {
        if (Volatile.Read(ref _attachment) != attachment)
            return;

        // A dispatcher-side reattach can overtake a worker's queued cleanup.
        ClearBindings();
        try
        {
            Bind(attachment);
        }
        catch
        {
            Interlocked.CompareExchange(ref _attachment, null, attachment);
            ClearBindings();
            throw;
        }
    }

    private void Bind(object attachment)
    {
        // Each attachment owns its callbacks. A queued event from an earlier
        // attachment cannot mutate the new collection, even on slot reuse.
        void Dispatch(Action action)
        {
            void Run()
            {
                if (Volatile.Read(ref _attachment) == attachment)
                    action();
            }

            if (_viewModel.UIThread.CheckAccess())
                Run();
            else
                _viewModel.UIThread.BeginInvoke(Run);
        }

        void Add(IMonster monster)
        {
            if (Handlers().Any(h => ReferenceEquals(h.Context, monster)))
                return;
            var handler = new MonsterContextHandler(_context.Game, monster, _targetDetectionService, _config);
            handler.SelectionChanged += Refresh;
            _viewModel.Monsters.Add(handler);
        }

        void Spawn(object sender, IMonster monster) => Dispatch(() =>
        {
            Add(monster);
            CalculateVisibleMonsters();
        });

        void Despawn(object sender, IMonster monster) => Dispatch(() =>
        {
            var handler = Handlers().FirstOrDefault(h => ReferenceEquals(h.Context, monster));
            if (handler == null)
                return;
            handler.SelectionChanged -= Refresh;
            _viewModel.Monsters.Remove(handler);
            handler.Dispose();
            CalculateVisibleMonsters();
        });

        void Refresh() => Dispatch(CalculateVisibleMonsters);
        void ConfigChanged(object sender, PropertyChangedEventArgs args) => Refresh();
        void Inferred(object sender, InferTargetChangedEventArgs args) => Refresh();

        void Detach()
        {
            _config.TargetMode.PropertyChanged -= ConfigChanged;
            _config.IsTargetingEnabled.PropertyChanged -= ConfigChanged;
            _config.ShowOnlyTarget.PropertyChanged -= ConfigChanged;
            _context.Game.OnMonsterSpawn -= Spawn;
            _context.Game.OnMonsterDespawn -= Despawn;
            _targetDetectionService.OnTargetChanged -= Inferred;
            _viewModel.Monster = null;
            foreach (var handler in Handlers())
            {
                handler.SelectionChanged -= Refresh;
                handler.Dispose();
            }
            _viewModel.Monsters.Clear();
            _viewModel.VisibleMonsters = 0;
            _viewModel.MonstersCount = 0;
        }

        _detach = Detach;
        _config.TargetMode.PropertyChanged += ConfigChanged;
        _config.IsTargetingEnabled.PropertyChanged += ConfigChanged;
        _config.ShowOnlyTarget.PropertyChanged += ConfigChanged;
        _context.Game.OnMonsterSpawn += Spawn;
        _context.Game.OnMonsterDespawn += Despawn;
        _targetDetectionService.OnTargetChanged += Inferred;
        // Subscribe before snapshotting. The game mutates this collection
        // under the same lock and raises events only after releasing it.
        // Child construction must run outside the lock.
        var roster = _context.Game.Monsters;
        IMonster[] snapshot;
        lock (roster)
            snapshot = roster.ToArray();
        foreach (var monster in snapshot)
            Add(monster);
        CalculateVisibleMonsters();
    }

    private IEnumerable<MonsterContextHandler> Handlers() =>
        _viewModel.Monsters.Cast<MonsterContextHandler>();

    public void UnhookEvents()
    {
        if (Interlocked.Exchange(ref _attachment, null) == null)
            return;

        if (_viewModel.UIThread.CheckAccess())
            ClearBindings();
        else
            _viewModel.UIThread.BeginInvoke(() =>
            {
                if (Volatile.Read(ref _attachment) == null)
                    ClearBindings();
            });
    }

    private void ClearBindings()
    {
        var detach = _detach;
        _detach = null;
        detach?.Invoke();
    }

    private void CalculateVisibleMonsters()
    {
        MonsterContextHandler[] targets = Handlers()
            .Where(it =>
            {
                Target target = MonsterTargetAdapter.Adapt(
                    config: _config,
                    lockOnTarget: it.Context.Target,
                    manualTarget: it.Context.ManualTarget,
                    inferredTarget: _targetDetectionService.Infer(it.Context)
                );

                it.LastTarget = target;
                if (WildsTrace.Current is { } trace)
                    trace.TargetState(it.TraceEntity, target, adapted: true);
                return it.IsAlive && target == Target.Self;
            }).ToArray();

        _viewModel.Monster = targets.SingleOrNull();
        _viewModel.VisibleMonsters = _config.ShowOnlyTarget.Value switch
        {
            true => targets.Length,
            false => targets.Length == 0 ? _viewModel.Monsters.Count : targets.Length,
        };
        _viewModel.MonstersCount = _viewModel.Monsters.Count;
    }
}