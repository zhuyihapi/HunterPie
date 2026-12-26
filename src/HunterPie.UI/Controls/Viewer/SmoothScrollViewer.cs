using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace HunterPie.UI.Controls.Viewer;

public class SmoothScrollViewer : ScrollViewer
{
    private double _totalOffset;
    private bool _isScrolling;

    public double CurrentOffset
    {
        get => (double)GetValue(CurrentOffsetProperty);
        set => SetValue(CurrentOffsetProperty, value);
    }
    public static readonly DependencyProperty CurrentOffsetProperty =
        DependencyProperty.Register(nameof(CurrentOffset), typeof(double), typeof(ScrollViewer), new PropertyMetadata(0.0, OnCurrentOffsetChanged));

    public bool IsHorizontal
    {
        get => (bool)GetValue(IsHorizontalProperty);
        set => SetValue(IsHorizontalProperty, value);
    }
    public static readonly DependencyProperty IsHorizontalProperty =
        DependencyProperty.Register(nameof(IsHorizontal), typeof(bool), typeof(ScrollViewer), new PropertyMetadata(false));

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        double limit = IsHorizontal ? ScrollableWidth : ScrollableHeight;
        if (limit <= 0)
            return;

        e.Handled = true;
        double current = IsHorizontal ? HorizontalOffset : VerticalOffset;
        double start = _isScrolling ? CurrentOffset : current;
        double target = Math.Clamp((_isScrolling ? _totalOffset : current) - e.Delta / 2.0, 0, limit);
        if (_isScrolling && target == _totalOffset)
            return;

        if (TryFindResource("Obsidian.ReducedMotion") is true)
        {
            BeginAnimation(CurrentOffsetProperty, null);
            _isScrolling = false;
            CurrentOffset = target;
            return;
        }
        _totalOffset = target;
        _isScrolling = true;
        var animation = new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += OnAnimationCompleted;
        BeginAnimation(CurrentOffsetProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void OnAnimationCompleted(object sender, EventArgs e)
    {
        CurrentOffset = _totalOffset;
        BeginAnimation(CurrentOffsetProperty, null);
        _isScrolling = false;
    }

    private static void OnCurrentOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SmoothScrollViewer sv || e.NewValue is not double value)
            return;

        if (sv.IsHorizontal)
            sv.ScrollToHorizontalOffset(value);
        else
            sv.ScrollToVerticalOffset(value);
    }
}
