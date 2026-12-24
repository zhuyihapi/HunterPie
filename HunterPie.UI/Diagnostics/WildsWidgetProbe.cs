using System;
using System.Linq;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Monster;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;

namespace HunterPie.UI.Diagnostics;

#nullable enable

// Observe the actual content container, including the initial hidden state.
// The per-monster reason describes the presentation path in MonstersView.xaml.
internal sealed class WildsWidgetProbe(WildsTrace trace, Func<WildsStage?> getStage)
{
    private readonly object _gate = new();
    private BossMonsterViewModel[] _items = [];
    private WildsReason _widget;
    private FrameworkElement? _content;
    private WidgetContext? _context;
    private MonstersViewModel? _model;

    public void Attach(FrameworkElement? content, WidgetContext? context)
    {
        lock (_gate)
            AttachCore(content, context);
    }

    private void AttachCore(FrameworkElement? content, WidgetContext? context)
    {
        _items = [];
        if (_content != null && _model != null)
        {
            _content.IsVisibleChanged -= VisibilityChanged;
            _model.Monsters.CollectionChanged -= CollectionChanged;
            _model.PropertyChanged -= ModelChanged;
            _model.Config.ShowOnlyTarget.PropertyChanged -= ModelChanged;
            _model.Config.IsCompactModeEnabled.PropertyChanged -= ModelChanged;
            _model.Config.IsHealthBarEnabled.PropertyChanged -= ModelChanged;
        }

        _content = content;
        _context = context;
        _model = context?.ViewModel as MonstersViewModel;
        if (_content == null || _model == null)
            return;
        _items = _model.Monsters.ToArray();
        _content.IsVisibleChanged += VisibilityChanged;
        _model.Monsters.CollectionChanged += CollectionChanged;
        _model.PropertyChanged += ModelChanged;
        _model.Config.ShowOnlyTarget.PropertyChanged += ModelChanged;
        _model.Config.IsCompactModeEnabled.PropertyChanged += ModelChanged;
        _model.Config.IsHealthBarEnabled.PropertyChanged += ModelChanged;
        Refresh();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => Refresh();
    private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        lock (_gate)
        {
            if (_model == null || sender != _model.Monsters)
                return;
            _items = _model.Monsters.ToArray();
            Refresh();
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        lock (_gate)
        {
            if (_model == null || _content == null)
                return;
            if (args.PropertyName == nameof(MonstersViewModel.Monster) && sender == _model)
            {
                // Scan callbacks run inline. Use the last UI visibility and
                // membership snapshot so even a transition just before Stop survives.
                RecordPresentation(_model);
                return;
            }
            Refresh();
        }
    }

    internal static void Present(WildsTrace trace, WildsEntity? entity, bool selected, bool hasSelection,
        bool positiveHealth, bool targetOnly, bool compact, bool enabled, WildsReason widget, bool alive = true)
    {
        var selection = selected ? WildsReason.Selected :
            hasSelection ? WildsReason.OtherSelected :
            !positiveHealth ? WildsReason.NoHealth : WildsReason.NoSelection;
        trace.Observe(entity, WildsStep.Selection, selection);
        var bar = widget != WildsReason.WidgetVisible ? widget :
            !selected && hasSelection ? WildsReason.OtherSelected :
            !selected && targetOnly ? WildsReason.TargetOnly :
            !selected && compact ? WildsReason.CompactList :
            !alive ? WildsReason.NotAlive :
            !enabled ? WildsReason.BarDisabled : WildsReason.BarVisible;
        trace.Observe(entity, WildsStep.Bar, bar);
    }

    public void Refresh()
    {
        lock (_gate)
            RefreshCore();
    }

    private void RefreshCore()
    {
        var stage = getStage();
        var content = _content;
        if (content == null || _model == null)
        {
            if (stage != null)
                trace.Widget(stage, WildsReason.WidgetMissing);
            return;
        }
        if (!content.Dispatcher.CheckAccess())
            return;

        var context = _context!;
        var config = _model.Config;
        var state = context.State;
        var overlay = context.OverlaySettings;
        var widget = content.IsVisible ? WildsReason.WidgetVisible :
            !overlay.IsEnabled.Value ? WildsReason.OverlayDisabled :
            !config.Enabled.Value ? WildsReason.WidgetDisabled :
            overlay.HideWhenUnfocus.Value && !state.IsGameFocused ? WildsReason.Unfocused :
            config.HideWhenUiOpen.Value && state.IsGameHudVisible ? WildsReason.HudOpen :
            WildsReason.WidgetHidden;
        if (stage != null)
            trace.Widget(stage, widget);
        _widget = widget;
        foreach (var item in _items)
        {
            if (item is not MonsterContextHandler handler || handler.TraceEntity is not { } entity)
                continue;
            trace.Widget(entity.Stage, widget);
            handler.TraceBinding();
            trace.TargetState(entity, handler.LastTarget, adapted: true);
        }
        RecordPresentation(_model);
    }

    private void RecordPresentation(MonstersViewModel model)
    {
        var config = model.Config;
        var selected = model.Monster;
        foreach (var item in _items)
        {
            if (item.TraceEntity is not { } entity)
                continue;
            double health = item is MonsterContextHandler handler ? handler.Context.Health : item.Health;
            Present(trace, entity, selected == item, selected != null, health > 0,
                config.ShowOnlyTarget.Value, config.IsCompactModeEnabled.Value, config.IsHealthBarEnabled.Value, _widget,
                item is not MonsterContextHandler || item.IsAlive);
        }
    }
}
