using HunterPie.UI.Controls.Progress;
using HunterPie.UI.Diagnostics;
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace HunterPie.UI.Overlay.Widgets.Monster;

#nullable enable

internal sealed record HealthSample(double Current, double Maximum, long Timestamp, int Stage);

// Only the main fill animation consumes snapshots. Damage, eligibility and text
// keep their original notifications. An old model cannot update a new gauge.
internal sealed class HealthFeed
{
    private readonly object _gate = new();
    private bool _closed;
    private HealthSample? _latest;
    public event Action? Changed;
    public HealthSample? Latest { get { lock (_gate) return _latest; } }

    public void Publish(HealthSample sample)
    {
        lock (_gate)
        {
            if (_closed || _latest?.Timestamp > sample.Timestamp)
                return;
            _latest = sample;
        }
        Changed?.Invoke();
    }

    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _latest = null;
        }
        Changed?.Invoke();
    }
}

internal sealed class HealthPresentation
{
    private readonly Gauge _bar;
    private readonly BindingBase? _current, _max;
    private HealthFeed? _source;
    private readonly object _gate = new();
    private bool _queued;
    private long _enqueue, _lastShow;
    private int? _stage;
    private HudPhase _phase;
    private HealthSample? _render;
    private HudTiming? _timing;
    private bool _first;

    public HealthPresentation(Gauge bar)
    {
        _bar = bar;
        _current = BindingOperations.GetBindingBase(bar, Gauge.CurrentProperty);
        _max = BindingOperations.GetBindingBase(bar, Gauge.MaxProperty);
        bar.DataContextChanged += (_, _) => Refresh();
        bar.IsVisibleChanged += (_, _) => Refresh();
        bar.Loaded += (_, _) => Refresh();
        bar.Unloaded += (_, _) => Bind(null);
        Refresh();
    }

    private void Refresh() => Bind(_bar.IsLoaded && _bar.IsVisible
        ? (_bar.DataContext as MonsterContextHandler)?.Samples : null);

    internal void Bind(HealthFeed? source)
    {
        if (_source == source)
            return;
        CancelRender();
        if (_source != null)
            _source.Changed -= Schedule;
        _source = source;
        if (source == null)
        {
            if (_current != null)
                _bar.SetBinding(Gauge.CurrentProperty, _current);
            if (_max != null)
                _bar.SetBinding(Gauge.MaxProperty, _max);
            return;
        }
        BindingOperations.ClearBinding(_bar, Gauge.CurrentProperty);
        BindingOperations.ClearBinding(_bar, Gauge.MaxProperty);
        _first = true;
        source.Changed += Schedule;
        Schedule();
    }

    private void Schedule()
    {
        lock (_gate)
        {
            if (_queued)
            {
                HudTiming.Current?.Replaced();
                return;
            }
            _queued = true;
            _enqueue = Stopwatch.GetTimestamp();
        }
        _bar.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, Apply);
    }

    private void Apply()
    {
        long start = Stopwatch.GetTimestamp();
        long enqueue;
        HealthSample? sample;
        lock (_gate)
        {
            _queued = false;
            enqueue = _enqueue;
            sample = _source?.Latest;
        }
        if (_source == null)
            return;
        if (_render != null)
            _timing?.Replaced();
        CancelRender();
        if (sample == null)
        {
            _bar.Current = _bar.Max = 0;
            return;
        }
        _phase = _stage.HasValue && _stage != sample.Stage ? HudPhase.Stage :
            !_first ? HudPhase.Steady :
            _lastShow != 0 && Stopwatch.GetElapsedTime(_lastShow, start).TotalMilliseconds <= 500
                ? HudPhase.Retarget : HudPhase.FirstShow;
        if (_first)
            _lastShow = start;
        _first = false;
        _stage = sample.Stage;

        _bar.Max = sample.Maximum;
        _bar.Current = sample.Current;
        if (HudTiming.Current is not { } timing)
            return;
        _timing = timing;
        _render = sample;
        timing.Record(_phase, HudPoint.Enqueue, sample.Timestamp, enqueue);
        timing.Record(_phase, HudPoint.Dispatch, sample.Timestamp, start);
        timing.Record(_phase, HudPoint.Applied, sample.Timestamp, Stopwatch.GetTimestamp());
        _bar.LayoutUpdated += Layout;
        CompositionTarget.Rendering += Render;
    }

    private void Layout(object? sender, EventArgs args)
    {
        _bar.LayoutUpdated -= Layout;
        if (_render != null)
            _timing?.Record(_phase, HudPoint.Layout, _render.Timestamp, Stopwatch.GetTimestamp());
    }

    private void Render(object? sender, EventArgs args)
    {
        if (_bar.IsVisible && _render != null)
            _timing?.Record(_phase, HudPoint.Render, _render.Timestamp, Stopwatch.GetTimestamp());
        CancelRender();
    }

    private void CancelRender()
    {
        if (_render == null)
            return;
        _bar.LayoutUpdated -= Layout;
        CompositionTarget.Rendering -= Render;
        _render = null;
        _timing = null;
    }
}
