using HunterPie.Features.Settings.ViewModels;
using HunterPie.UI.Controls.TextBox.Events;
using HunterPie.UI.Diagnostics;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace HunterPie.Features.Settings.Views;
/// <summary>
/// Interaction logic for SettingsView.xaml
/// </summary>
public partial class SettingsView : UserControl
{
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private string _pendingQuery = string.Empty;

    public SettingsView()
    {
        InitializeComponent();
        _searchTimer.Tick += ApplySearch;
        Loaded += (_, _) =>
        {
            if (DataContext is SettingsViewModel vm)
            {
                if (_pendingQuery.Length == 0)
                    vm.ClearSearch();
                else
                    vm.Search(_pendingQuery);
            }
        };
        Unloaded += (_, _) =>
        {
            _searchTimer.Stop();
            if (DataContext is SettingsViewModel vm)
                vm.ClearSearch();
        };
    }

    private void OnSearchTextChanged(object? sender, SearchTextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _pendingQuery = e.Text;
        if (_pendingQuery.Length == 0)
            ApplySearch(this, EventArgs.Empty);
        else
            _searchTimer.Start();
    }

    private void ApplySearch(object? sender, EventArgs e)
    {
        _searchTimer.Stop();
        if (DataContext is SettingsViewModel vm)
            vm.Search(_pendingQuery);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.ChangeSettingsGroup();
    }

    private void TogglePerformanceLog(object sender, RoutedEventArgs e) => PerformanceLog.Current.Toggle();

    private void MarkIncident(object sender, RoutedEventArgs e) => PerformanceLog.Current.MarkIncident();

    private void ProfileAllocations(object sender, RoutedEventArgs e) => PerformanceLog.Current.Profile(true);

    private void DisableAllocations(object sender, RoutedEventArgs e) => PerformanceLog.Current.Profile(false);

    private void OpenPerformanceLogs(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(PerformanceLog.Folder);
            HunterPie.Core.System.BrowserService.OpenFolder(PerformanceLog.Folder);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Performance logs");
        }
    }

    private void OnTitleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
