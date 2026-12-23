using System;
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
    private FrameworkElement? _content;
    private WidgetContext? _context;
    private MonstersViewModel? _model;

    public void Attach(FrameworkElement? content, WidgetContext? context)
    {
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
        _content.IsVisibleChanged += VisibilityChanged;
        _model.Monsters.CollectionChanged += CollectionChanged;
        _model.PropertyChanged += ModelChanged;
        _model.Config.ShowOnlyTarget.PropertyChanged += ModelChanged;
        _model.Config.IsCompactModeEnabled.PropertyChanged += ModelChanged;
        _model.Config.IsHealthBarEnabled.PropertyChanged += ModelChanged;
        Refresh();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => Refresh();
    private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args) => Refresh();
    private void ModelChanged(object? sender, PropertyChangedEventArgs args) => Refresh();

    internal static void Present(WildsTrace trace, WildsEntity? entity, bool selected, bool hasSelection,
        bool positiveHealth, bool targetOnly, bool compact, bool enabled, WildsReason widget)
    {
        var selection = selected ? WildsReason.Selected :
            hasSelection ? WildsReason.OtherSelected :
            !positiveHealth ? WildsReason.NoHealth : WildsReason.NoSelection;
        trace.Observe(entity, WildsStep.Selection, selection);
        var bar = widget != WildsReason.WidgetVisible ? widget :
            !selected && hasSelection ? WildsReason.OtherSelected :
            !selected && targetOnly ? WildsReason.TargetOnly :
            !selected && compact ? WildsReason.CompactList :
            !enabled ? WildsReason.BarDisabled : WildsReason.BarVisible;
        trace.Observe(entity, WildsStep.Bar, bar);
    }

    public void Refresh()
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
        foreach (var item in _model.Monsters)
        {
            if (item is not MonsterContextHandler handler || handler.TraceEntity is not { } entity)
                continue;
            trace.Widget(entity.Stage, widget);
            handler.TraceBinding();
            trace.TargetState(entity, handler.LastTarget, adapted: true);
            Present(trace, entity, _model.Monster == item, _model.Monster != null, handler.Context.Health > 0,
                config.ShowOnlyTarget.Value, config.IsCompactModeEnabled.Value, config.IsHealthBarEnabled.Value, widget);
        }
    }
}
