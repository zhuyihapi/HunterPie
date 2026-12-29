using HunterPie.Features.Settings.ViewModels;
using HunterPie.UI.Controls.TextBox.Events;
using HunterPie.UI.Main.Views;
using System;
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
        Modified.Content = StudioText.T(24);
        Reset.Content = StudioText.T(9);
        _searchTimer.Tick += ApplySearch;
        Loaded += (_, _) =>
        {
            if (DataContext is SettingsViewModel vm)
            {
                if (_pendingQuery.Length == 0)
                    vm.ClearSearch();
                else
                    vm.Search(_pendingQuery, Modified.IsChecked == true);
            }
        };
        Unloaded += (_, _) =>
        {
            _searchTimer.Stop();
            if (DataContext is SettingsViewModel vm)
                vm.ClearSearch();
        };
    }

    internal void SetQuery(string query)
    {
        Modified.IsChecked = false;
        SearchBox.SetQuery(query);
        _pendingQuery = query;
        ApplySearch(this, EventArgs.Empty);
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
            vm.Search(_pendingQuery, Modified.IsChecked == true);
    }

    private void FilterModified(object sender, RoutedEventArgs e) => ApplySearch(sender, e);

    private void ResetCategory(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || vm.CurrentTabIndex < 0 ||
            vm.Categories[vm.CurrentTabIndex] is not ConfigurationCategoryTab tab) return;
        if (MessageBox.Show(tab.Category.Name + " → " + StudioText.T(23) + "?", StudioText.T(9),
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        foreach (var group in tab.Category.Groups)
            foreach (var row in group.Properties)
                if (row is HunterPie.UI.Settings.ViewModels.ConfigurationPropertyViewModel property)
                    property.ResetValue?.Invoke();
        ApplySearch(sender, e);
    }

    private void OnTitleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
