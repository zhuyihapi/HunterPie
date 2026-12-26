using HunterPie.UI.Diagnostics;
using HunterPie.UI.Logging.Entity;
using HunterPie.UI.Logging.ViewModels;
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using static HunterPie.UI.Main.Views.StudioText;

namespace HunterPie.UI.Logging.Views;

public partial class ConsoleView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan _cpu;
    private long _time;
    private int _sample;
    private ListCollectionView? _logs;
    private object? _last;

    public ConsoleView()
    {
        InitializeComponent();
        Heading.Text = T(4);
        Follow.Content = T(20);
        Filter.ToolTip = T(6);
        Level.Items.Add("∗");
        foreach (var level in Enum.GetValues<LogLevel>()) Level.Items.Add(level);
        Level.SelectedIndex = 0;
        Filter.TextChanged += (_, _) => _logs?.Refresh();
        Level.SelectionChanged += (_, _) => _logs?.Refresh();
        _timer.Tick += (_, _) => Sample();
        IsVisibleChanged += (_, _) =>
        {
            _timer.IsEnabled = IsVisible;
            if (!IsVisible)
            {
                Lines.ItemsSource = null;
                _logs = null;
                _last = null;
                return;
            }
            if (DataContext is ConsoleViewModel vm)
            {
                _logs = new ListCollectionView(vm.Logs)
                {
                    Filter = item => item is LogString log && (Level.SelectedIndex == 0 || Equals(Level.SelectedItem, log.Level))
                        && log.Message.Contains(Filter.Text, StringComparison.CurrentCultureIgnoreCase)
                };
                Lines.ItemsSource = _logs;
            }
            _time = 0;
            Sample();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Sample()
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        long now = Stopwatch.GetTimestamp();
        double usage = _time == 0 ? 0 : (cpu - _cpu).TotalSeconds / Stopwatch.GetElapsedTime(_time, now).TotalSeconds / Environment.ProcessorCount;
        _time = now;
        _cpu = cpu;
        Stats.Text = $"CPU   {usage:P1}          RAM   {process.WorkingSet64 / 1048576} MiB          GC   {GC.GetTotalMemory(false) / 1048576} MiB";
        if (History.Points.Count >= 60) History.Points.RemoveAt(0);
        History.Points.Add(new Point(_sample++, 1 - Math.Clamp(usage, 0, 1)));
        if (Follow.IsChecked == true && Lines.Items.Count > 0 && Lines.Items[^1] != _last)
            Lines.ScrollIntoView(_last = Lines.Items[^1]);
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

}
