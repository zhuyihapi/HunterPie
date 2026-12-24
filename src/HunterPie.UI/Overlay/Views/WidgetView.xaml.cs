using HunterPie.Core.Observability.Logging;
using HunterPie.UI.Overlay.Enums;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Platform.Windows.Native;
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.ComponentModel;

namespace HunterPie.UI.Overlay.Views;

/// <summary>
/// Interaction logic for WidgetView.xaml
/// </summary>
public partial class WidgetView
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private nint? _hWnd;
    private readonly object _sync = new();
    private bool _isClosed;
    private readonly DispatcherTimer _topmost = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private WidgetContext _observed;

    public WidgetContext Context => (WidgetContext)DataContext;

    private readonly Diagnostics.PerformanceLog _log;
    private readonly EventHandler _layoutUpdated;

    public WidgetView() : this(Diagnostics.PerformanceLog.Current) { }

    internal WidgetView(Diagnostics.PerformanceLog log, EventHandler layoutUpdated = null)
    {
        _log = log;
        _layoutUpdated = layoutUpdated ?? ((_, _) => _log.GapTiming?.Layout());
        InitializeComponent();

        _topmost.Tick += (_, _) => ForceAlwaysOnTop();
        IsVisibleChanged += (_, _) => Observe();
        DataContextChanged += (_, _) => Observe();
    }

    private void Observe()
    {
        _topmost.Stop();
        LayoutUpdated -= _layoutUpdated;
        CompositionTarget.Rendering -= OnRender;
        if (_observed != null)
        {
            _observed.DevelopmentSettings.IsRenderTimeEnabled.PropertyChanged -= MetricsChanged;
            _log.PropertyChanged -= MetricsChanged;
            _observed.ResetRenderTime();
            _observed = null;
        }

        if (_isClosed || !IsVisible || Context == null)
            return;
        _observed = Context;
        _observed.DevelopmentSettings.IsRenderTimeEnabled.PropertyChanged += MetricsChanged;
        _log.PropertyChanged += MetricsChanged;
        RefreshMetrics();
        ForceAlwaysOnTop();
        _topmost.Start();
    }

    private void MetricsChanged(object sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not ("Value" or "IsRecording"))
            return;
        if (Dispatcher.CheckAccess())
            RefreshMetrics();
        else
            Dispatcher.BeginInvoke(RefreshMetrics);
    }

    private void RefreshMetrics()
    {
        LayoutUpdated -= _layoutUpdated;
        CompositionTarget.Rendering -= OnRender;
        if (_observed != null && _log.GapTiming != null)
            LayoutUpdated += _layoutUpdated;
        _observed?.ResetRenderTime();
        if (_observed != null && (_observed.DevelopmentSettings.IsRenderTimeEnabled.Value ||
            _log.IsRecording))
            CompositionTarget.Rendering += OnRender;
    }

    internal void UpdateFlags()
    {
        nint hWnd = GetHandle();

        uint styles = User32.GetWindowLong(hWnd, User32.GWL_EXSTYLE);

        if (Context.State.IsDesignModeEnabled)
            styles &= ~(uint)User32.EX_WINDOW_STYLES.WS_EX_TRANSPARENT;
        else
            styles |= (uint)User32.EX_WINDOW_STYLES.WS_EX_TRANSPARENT;

        User32.SetWindowLong(hWnd, User32.GWL_EXSTYLE, styles);
    }

    private void OnRender(object sender, object e)
    {
        if (_observed == null || e is not RenderingEventArgs frame)
            return;
        _log.RecordFrame(frame.RenderingTime);
        _observed.UpdateRenderTime(frame.RenderingTime);
    }

    protected override void OnClosed(EventArgs e)
    {
        lock (_sync)
        {
            _isClosed = true;
            if (_flagsSource != null)
                _flagsSource.PropertyChanged -= OnWidgetTypeChanged;
            _flagsSource = null;
            Observe();
            base.OnClosed(e);
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        double step = 0.05 * (e.Delta > 0 ? 1 : -1);

        if (Keyboard.IsKeyDown(Key.LeftCtrl))
            Context.ViewModel.Settings.Opacity.Current += step;
        else
            Context.ViewModel.Settings.Scale.Current += step;
    }

    private WidgetViewModel _flagsSource;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
            return;
        SetFlags();
        if (_flagsSource != null)
            _flagsSource.PropertyChanged -= OnWidgetTypeChanged;
        _flagsSource = Context.ViewModel;
        _flagsSource.PropertyChanged += OnWidgetTypeChanged;
    }

    private void OnWidgetTypeChanged(object sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WidgetViewModel.Type))
            Dispatcher.BeginInvoke(SetFlags);
    }

    private void SetFlags()
    {
        if (_isClosed)
            return;
        nint hWnd = GetHandle();

        uint currentStyle = User32.GetWindowLong(hWnd, User32.GWL_EXSTYLE);

        uint flags = Context.ViewModel.Type switch
        {
            WidgetType.ClickThrough => User32.CLICK_THROUGH_FLAGS,
            WidgetType.Window => User32.WINDOW_FLAGS,
            _ => throw new ArgumentOutOfRangeException(nameof(WidgetType))
        };

        User32.SetWindowLong(
            hwnd: hWnd,
            index: User32.GWL_EXSTYLE,
            style: currentStyle | flags
        );
    }

    private void ForceAlwaysOnTop()
    {
        lock (_sync)
            if (_isClosed)
                return;

        if (Context.State.IsDesignModeEnabled)
            return;

        nint hWnd = GetHandle();

        User32.SetWindowPos(
            hWnd: hWnd,
            hWndInsertAfter: -1,
            x: 0,
            y: 0,
            cx: 0,
            cy: 0,
            uFlags: User32.DEFAULT_FLAGS
        );
    }

    private nint GetHandle()
    {
        return _hWnd ??= new WindowInteropHelper(this).EnsureHandle();
    }
}