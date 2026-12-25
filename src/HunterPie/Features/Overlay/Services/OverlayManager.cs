using HunterPie.Core.Architecture;
using HunterPie.Core.Client.Configuration.Versions;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Input;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.UI.Overlay.Service;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Views;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Threading;
using ClientConfig = HunterPie.Core.Client.ClientConfig;

namespace HunterPie.Features.Overlay.Services;

internal class OverlayManager(
    Dispatcher dispatcher,
    IHotkeyService hotkeyService,
    V5Config config) : Bindable, IOverlay, IOverlayState, IDisposable
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly LinkedList<WidgetView> _widgets = new();
    // The application metrics widget is registered before any game is attached.
    private readonly HashSet<WidgetView> _sessionWidgets = new();

    private readonly Dispatcher _dispatcher = dispatcher;
    private readonly IHotkeyService _hotkeyService = hotkeyService;
    private readonly V5Config _config = config;

    public bool IsDesignModeEnabled
    {
        get;
        internal set
        {
            SetValue(ref field, value);

            foreach (WidgetView widget in _widgets)
                widget.UpdateFlags();
        }
    }

    public bool IsGameHudVisible { get; internal set => SetValue(ref field, value); }
    public bool IsGameFocused { get; internal set => SetValue(ref field, value); }

    private readonly Stack<Action> _detach = new();
    private IContext? _context;

    public void Setup(IContext context, Task? exit = null)
    {
        if (_context == context)
            return;
        Dispose();
        _context = context;

        bool Active() => _context == context && exit?.IsCompleted != true;
        void Update(Action update)
        {
            if (_dispatcher.CheckAccess())
            {
                if (Active())
                    update();
            }
            else
                _dispatcher.BeginInvoke(() => { if (Active()) update(); });
        }

        void Focus(object? sender, EventArgs e) => Update(() => IsGameFocused = true);
        void Blur(object? sender, EventArgs e) => Update(() => IsGameFocused = false);
        void Hud(object? sender, IGame game) => Update(() => IsGameHudVisible = game.IsHudOpen);

        void RegisterKey(string key, Action callback)
        {
            int id = _hotkeyService.Register(key, () => Update(callback));
            if (id > 0)
                _detach.Push(() => _hotkeyService.Unregister(id));
        }

        RegisterKey(_config.Overlay.ToggleDesignMode, () => IsDesignModeEnabled = !IsDesignModeEnabled);
        RegisterKey(_config.Overlay.ToggleVisibility, () => _config.Overlay.IsEnabled.Value = !_config.Overlay.IsEnabled);
        context.Process.Focus += Focus;
        _detach.Push(() => context.Process.Focus -= Focus);
        context.Process.Blur += Blur;
        _detach.Push(() => context.Process.Blur -= Blur);
        context.Game.OnHudStateChange += Hud;
        _detach.Push(() => context.Game.OnHudStateChange -= Hud);
        IsGameHudVisible = context.Game.IsHudOpen;
    }

    internal void Detach()
    {
        _context = null;
        while (_detach.TryPop(out Action? release))
            _logger.CatchAndLog(release);
    }

    public void Dispose()
    {
        Detach();
        foreach (WidgetView widget in new List<WidgetView>(_sessionWidgets))
            Unregister(widget);
        IsDesignModeEnabled = false;
        IsGameFocused = false;
        IsGameHudVisible = false;
    }

    public WidgetView Register(WidgetViewModel viewModel)
    {
        WidgetView widget = _dispatcher.Invoke(() => new WidgetView
        {
            DataContext = new WidgetContext(
                viewModel: viewModel,
                overlaySettings: ClientConfig.Config.Overlay,
                developmentSettings: ClientConfig.Config.Development,
                state: this
            )
        }, DispatcherPriority.Send);

        _widgets.AddLast(widget);
        if (_context != null)
            _sessionWidgets.Add(widget);

        _logger.Debug($"Registered overlay widget {viewModel.Title} ({viewModel.GetType().Name})");

        try
        {
            widget.Show();
            return widget;
        }
        catch
        {
            // The initializer has not received the window yet.
            Unregister(widget);
            throw;
        }
    }

    public void Unregister(WidgetView? widget)
    {
        if (widget is null || !_widgets.Remove(widget))
            return;

        _sessionWidgets.Remove(widget);
        _logger.CatchAndLog(widget.Close);

        _logger.Debug($"Removed overlay widget {(widget.DataContext as WidgetContext)?.ViewModel.Title}");
    }
}