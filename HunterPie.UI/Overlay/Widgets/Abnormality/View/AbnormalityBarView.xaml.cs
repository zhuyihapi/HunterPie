using HunterPie.UI.Overlay.Widgets.Abnormality.ViewModel;
using System;
using System.Windows;
using System.Windows.Threading;

namespace HunterPie.UI.Overlay.Widgets.Abnormality.View;

/// <summary>
/// Interaction logic for AbnormalityBarView.xaml
/// </summary>
public partial class AbnormalityBarView
{
    private readonly DispatcherTimer _sortTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(500)
    };

    public AbnormalityBarView()
    {
        InitializeComponent();
        _sortTimer.Tick += (_, _) => Sort();
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    private void Sort() => (DataContext as AbnormalityBarViewModel)?.SortAbnormalities();

    private void UpdateTimer()
    {
        bool active = IsLoaded && IsVisible;
        if (active && !_sortTimer.IsEnabled)
            Sort();
        _sortTimer.IsEnabled = active;
    }

    private void OnLoad(object sender, RoutedEventArgs e) => UpdateTimer();

    private void OnUnload(object sender, RoutedEventArgs e) => _sortTimer.Stop();
}
