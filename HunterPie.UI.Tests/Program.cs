using HunterPie.Core.Architecture;
using HunterPie.UI.Controls.Viewer;
using HunterPie.UI.Settings;
using HunterPie.UI.Settings.Models;
using HunterPie.UI.Settings.ViewModels;
using HunterPie.UI.Settings.Views;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        _ = new Application();
        ConfigurationTemplateProvider.Register(typeof(ConfigurationPropertyViewModel),
            DataTemplateFactory.Create<Button>());
        Observable<bool> enabled = new(false);
        Observable<bool> second = new(true);
        var row = new ConfigurationPropertyViewModel
        {
            Name = "Test", Group = "Test", Description = "", RequiresRestart = false,
            Conditions = [new(enabled, true), new(second, true)]
        };
        var groups = new List<ConfigurationGroup> { new("Test", [row]) };
        var view = new SettingsGroupsView { ItemsSource = groups };
        double Height()
        {
            view.Measure(new Size(400, 300));
            view.Arrange(new Rect(0, 0, 400, 300));
            view.UpdateLayout();
            return Find<ScrollViewer>(view).ExtentHeight;
        }

        Check(Height() == 0, "initially hidden");
        enabled.Value = true;
        Check(Height() > 0, "condition enabled");
        row.IsMatch = false;
        Check(Height() == 0, "no search results");
        row.IsMatch = true;
        Check(Height() > 0, "cleared search");
        second.Value = false;
        Check(Height() == 0, "second condition");
        for (int i = 0; i < 100; i++)
            groups.Add(new($"Group {i}", [new ConfigurationPropertyViewModel
            {
                Name = "Plain", Group = "", Description = "", RequiresRestart = false, Conditions = []
            }]));
        view.ItemsSource = groups.ToArray();
        Check(Height() > 300, "scrollable groups");
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Height();
        int realized = 0;
        for (int i = 0; i < groups.Count; i++)
            if (view.ItemContainerGenerator.ContainerFromIndex(i) != null)
                realized++;
        Check(realized > 0 && realized < 20, $"realized {realized}/{groups.Count} groups");
        var scroll = Find<SmoothScrollViewer>(view);
        for (int i = 0; i < 6; i++)
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120)
                { RoutedEvent = Mouse.MouseWheelEvent });
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Height();
        Check(Math.Abs(scroll.VerticalOffset - 360) < 1, $"wheel offset {scroll.VerticalOffset}");
    }

    private static T Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T result)
            return result;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is T child)
                return child;
        return null;
    }

    private static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }
}
