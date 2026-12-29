using HunterPie.Features.Settings.ViewModels;
using HunterPie.Core.Domain.Enums;
using HunterPie.UI.Diagnostics;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Abnormality.ViewModel;
using System.Globalization;
using System.IO;
using System.Threading;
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

internal static partial class Program
{
    private static void CheckLocalToast()
    {
        new HunterPie.Internal.Initializers.AppNotificationsInitializer().Init().GetAwaiter().GetResult();
        var items = HunterPie.Features.Notification.InAppNotificationService.Notifications;
        var options = new HunterPie.Core.Notification.Model.NotificationOptions(
            HunterPie.Core.Notification.Model.NotificationType.Info, "Local", "Ready", TimeSpan.FromSeconds(1));
        var pending = HunterPie.Core.Notification.NotificationService.Show(options);
        Until(() => pending.IsCompleted, "local notification dispatched");
        var id = pending.GetAwaiter().GetResult();
        Check(items.Count == 1 && items[0].Title == options.Title && items[0].IsVisible, "local toast shown");
        HunterPie.Core.Notification.NotificationService.Update(id, options with { Title = "Finished" });
        Check(items.Count == 1 && items[0].Title == "Finished", "local toast updated in place");
        Until(() => items.Count == 0, "local toast expires");
    }

    private static void CheckOverlay()
    {
        var bar = new AbnormalityBarViewModel(new());
        var a = new AbnormalityViewModel { Timer = 4 };
        var b = new AbnormalityViewModel { Timer = 2 };
        var c = new AbnormalityViewModel { Timer = 2 };
        var items = bar.Abnormalities;
        items.Add(a);
        items.Add(b);
        items.Add(c);
        int changes = 0;
        items.CollectionChanged += (_, _) => changes++;
        bar.SortAbnormalities();
        Check(changes == 0 && items[0] == a, "sort off");
        bar.Config.SortByAlgorithm.Value = SortBy.Lowest;
        bar.SortAbnormalities();
        Check(items[0] == b && items[1] == c && items[2] == a, "stable ascending effects");
        changes = 0;
        for (int i = 0; i < 1000; i++)
            bar.SortAbnormalities();
        Check(changes == 0 && bar.Abnormalities == items, "unchanged effects keep collection and order");
        a.Timer = 1;
        bar.SortAbnormalities();
        Check(changes == 1 && items[0] == a, "timer refresh moves one item");
        items.Remove(b);
        bar.Config.SortByAlgorithm.Value = SortBy.Highest;
        bar.SortAbnormalities();
        Check(items[0] == c && items[1] == a, "descending after expiration");

        var tray = new HunterPie.UI.Overlay.Widgets.Abnormality.View.AbnormalityBarView
        {
            DataContext = bar,
            Template = new ControlTemplate(typeof(UserControl))
        };
        var host = new Window
        {
            Content = tray, Width = 50, Height = 50, Opacity = 0,
            ShowActivated = false, ShowInTaskbar = false
        };
        try
        {
            host.Show();
            Pump(80);
            a.Timer = 5;
            Pump(650);
            Check(items[0] == a, "visible tray sorts updated timers");
            host.Hide();
            a.Timer = 1;
            Pump(650);
            Check(items[0] == a, "hidden tray suspends sorting");
            host.Show();
            Pump(80);
            Check(items[0] == c, "tray resumes immediately");
        }
        finally
        {
            host.Close();
        }

        var context = new WidgetContext(bar, null, new(), null);
        void Frame(int ms) => context.UpdateRenderTime(TimeSpan.FromMilliseconds(ms));
        Frame(1);
        Frame(17);
        Check(context.RenderTime == 0, "frame text disabled");
        context.DevelopmentSettings.IsRenderTimeEnabled.Value = true;
        Frame(30);
        Frame(40);
        Check(context.RenderTime == 10, "frame text enabled");
        context.ResetRenderTime();
        Frame(5000);
        Check(context.RenderTime == 10, "ignore hidden interval");
        context.DevelopmentSettings.IsRenderTimeEnabled.Value = false;
        Frame(5020);
        context.DevelopmentSettings.IsRenderTimeEnabled.Value = true;
        Frame(5070);
        Check(context.RenderTime == 10, "ignore disabled interval");
    }

    [STAThread]
    private static void Main()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (Environment.GetEnvironmentVariable("HUNTERPIE_BAR_REPLAY") == "1" ||
            int.TryParse(Environment.GetEnvironmentVariable("HUNTERPIE_HUD_REPLAY"), out _))
        {
            if (Environment.GetEnvironmentVariable("HUNTERPIE_BAR_DEBUG") != null)
                new HunterPie.Internal.Initializers.MapperFactoryInitializer().Init().GetAwaiter().GetResult();
            CheckMonsterSelection();
            return;
        }
        CheckGameSessions();
        CheckSidebar();
        CheckLocalToast();
        CheckNavigation();
        CheckStudio();
        if (Environment.GetEnvironmentVariable("HUNTERPIE_STUDIO") == "1") return;
        CheckOverlay();
        CheckHudTiming();
        CheckMonsterSelection();
        CheckDamagePlots();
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
        Pump(500);
        Height();
        Check(Math.Abs(scroll.VerticalOffset - 360) < 1, $"wheel offset {scroll.VerticalOffset}");
        CheckSettingsCache();
        if (Environment.GetEnvironmentVariable("HUNTERPIE_REPLAY") == "1")
            ReplayCounters();
        CheckPerformanceLog();
    }

    private static void CheckSettingsCache()
    {
        const GameProcessType rise = GameProcessType.MonsterHunterRise;
        const GameProcessType world = GameProcessType.MonsterHunterWorld;
        Observable<GameProcessType> current = new(rise);
        int builds = 0;
        var rows = new Dictionary<GameProcessType, ConfigurationPropertyViewModel>();
        var vm = new SettingsViewModel(game =>
        {
            builds++;
            var row = new ConfigurationPropertyViewModel
            {
                Name = game.ToString(), Description = "", Group = "", RequiresRestart = false, Conditions = []
            };
            rows.Add(game, row);
            return [new ConfigurationCategoryGroup("Group", [
                new ConfigurationCategory("Tab", "", "", "", [new ConfigurationGroup("Rows", [row])])
            ])];
        }, [rise, world], current);

        var original = vm.Categories;
        Check(builds == 1, "build only the selected game");
        vm.Search("World");
        Check(!rows[rise].IsMatch, "filter first game");
        current.Value = world;
        vm.ChangeSettingsGroup();
        Check(rows[world].IsMatch && vm.CurrentTabIndex == 1, "filter follows game selection");
        vm.ClearSearch();
        for (int i = 0; i < 100; i++)
        {
            current.Value = i % 2 == 0 ? world : rise;
            vm.ChangeSettingsGroup();
        }
        Check(builds == 2 && ReferenceEquals(original, vm.Categories), "100 switches reuse two game models");
        Check(rows[rise].IsMatch, "cached search results reset");
    }

    private static void CheckPerformanceLog()
    {
        var log = PerformanceLog.Current;
        Check(!log.IsRecording && !log.IsProfiling && log.ProfileOnStart.Value,
            "automatic profiling waits for an explicit Debug start");
        string idle = log.Status;
        log.Toggle();
        string path = Path.Combine(PerformanceLog.Folder, log.Status);
        log.RecordScan(TimeSpan.FromMilliseconds(2));
        log.RecordScan(TimeSpan.FromMilliseconds(6));
        log.RecordSettings(TimeSpan.FromMilliseconds(3), true);
        log.RecordSettings(TimeSpan.FromMilliseconds(10), false);
        log.RecordFrame(TimeSpan.FromMilliseconds(10));
        log.RecordFrame(TimeSpan.FromMilliseconds(10));
        log.RecordFrame(TimeSpan.FromMilliseconds(26));
        Check(log.IsProfiling && HunterPie.Core.Domain.Scannable.MeasureAllocations, "Debug starts allocation profiling by default");
        Thread.Sleep(260);
        for (int i = 0; i < 300; i++)
            GC.KeepAlive(new byte[30000]);
        Pump(1100);
        StopTwice(log);
        Until(() => log.Status == idle, "return to idle after recording");
        CheckClosed(path);
        var lines = File.ReadAllLines(path);
        Check(lines.Length >= 2 && !log.IsRecording, "local CSV capture");
        var values = lines[1].Split(',');
        Check(values.Length == lines[0].Split(',').Length && values.Length == (Environment.GetEnvironmentVariable("HUNTERPIE_GAP_TRACE") == "1" ? 36 : 29), "CSV columns");
        Check(double.Parse(values[10], CultureInfo.InvariantCulture) >= 100, "detect UI stall");
        Check(values[11] == "2" && values[12] == "4.000" && values[13] == "6.000", "scan metrics");
        Check(values[14] == "1" && values[15] == "1" && values[16] == "10.000", "settings metrics");
        Check(values[24] == "1" && values[25] == "16.00" && values[26] == "16.00", "deduplicate overlay frames");
        Check(File.ReadAllLines(Path.ChangeExtension(path, "scans.csv"))[0].Contains("sync_alloc_bytes"), "scanner CSV");
        Check(Array.Exists(File.ReadAllLines(Path.ChangeExtension(path, "allocations-001.csv")),
            line => line.Contains("System.Byte[]")), "runtime allocation sampling");
        CheckGapTrace();
        CheckConcurrentSnapshots();
        CheckSlowScannerFile();
        CheckFlushCadence();
        CheckAllocationFlushFailure(false);
        CheckAllocationFlushFailure(true);
        CheckAllocationBacklog(false);
        CheckAllocationBacklog(true);
        CheckImmediateStop();
        CheckProfilePreference();
        CheckProfiling();
        CheckProfileFailure();
        CheckBlockedAllocationWriters();
        CheckBlockedReporter();
        CheckHistoryReporter();
        CheckRestartDuringWrite();
        CheckWriteFailure(failOnOpen: true);
        CheckWriteFailure(failOnOpen: false);
        CheckWriteFailure(failOnOpen: false, queueRestart: true);
        CheckExitTimeout();
        CheckProfileFailureOnRestart();
        CheckRecordingStorage();
        CheckRecordingAtShutdown();
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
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
