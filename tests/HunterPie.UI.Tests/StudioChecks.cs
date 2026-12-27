using HunterPie.DI;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.Main.Views;
using HunterPie.Core.Client.Configuration.Overlay;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static partial class Program
{
    private static void CheckStudio()
    {
        Check(StudioView.Align(709, 500, 1920, true) == 710 &&
            StudioView.Align(1419, 500, 1920, true) == 1420 &&
            StudioView.Align(213, 500, 1920, true) == 216 &&
            StudioView.Align(213, 500, 1920, false) == 213, "center, edge, grid and free drag");
        var widget = new MonsterWidgetConfig();
        var draft = new LayoutDraft([new("Boss", "Monster", 0, widget)]);
        var initial = draft[0];
        draft.Set(0, initial with { X = 17 });
        draft.Set(0, initial with { X = 22 }, true);
        Check(draft.Dirty && widget.Position.X == initial.X, "isolated drag");
        draft.Undo();
        Check(!draft.Dirty, "one undo per gesture");
        draft.Redo();
        draft.Layers[0].Locked = true;
        draft.Set(0, initial);
        widget.Position.Y = 91;
        draft.Apply();
        Check(widget.Position.X == 22 && widget.Position.Y == 91, "locked and unrelated values preserved");

        AddWidgetResources();
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source =
            new Uri("pack://application:,,,/HunterPie;component/Resources/Styles/Client.xaml") });
        foreach (string name in new[] { "Abnormalities", "Interface" })
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source =
                new Uri($"pack://application:,,,/HunterPie.UI;component/Resources/{name}.xaml") });
        var body = new MainBodyView { DataContext = DependencyContainer.Get<MainBodyViewModel>() };
        var window = new Window { Width = 1240, Height = 780, Content = body, ShowInTaskbar = false,
            ShowActivated = false, Left = -10000, Top = -10000 };
        void Pump()
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.Show();
        Pump();
        Click(body.SearchCommands);
        Check(body.Results.Items.Count > 6, "palette indexes settings");
        body.Palette.Visibility = Visibility.Collapsed;
        foreach (int route in new[] { 0, 1, 2, 3, 4, 5, 1 })
        {
            var sw = Stopwatch.StartNew();
            Click(body.WorkspaceLinks.Children.OfType<Button>().Single(b => Equals(b.CommandParameter, route)));
            Pump();
            if (route == 4)
            {
                var console = Find<HunterPie.UI.Logging.Views.ConsoleView>(body.Page);
                var logs = ((HunterPie.UI.Logging.ViewModels.ConsoleViewModel)console.DataContext).Logs;
                var sample = new HunterPie.UI.Logging.Entity.LogString { Message = "Studio fixture", Timestamp = "", Level = HunterPie.UI.Logging.Entity.LogLevel.Warn };
                logs.Add(sample);
                console.Filter.Text = "Studio fixture";
                Check(console.Lines.Items.Count == 1, "diagnostics search");
                console.Level.SelectedItem = HunterPie.UI.Logging.Entity.LogLevel.Error;
                Check(console.Lines.Items.Count == 0, "diagnostics level filter");
                logs.Remove(sample);
                console.Level.SelectedIndex = 0;
                console.Filter.Clear();
            }
            Console.WriteLine($"studio route={route} elapsed={sw.Elapsed.TotalMilliseconds:F1}ms");
            if (Environment.GetEnvironmentVariable("HUNTERPIE_STUDIO") == "1")
            {
                var image = new RenderTargetBitmap((int)body.ActualWidth, (int)body.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(body);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, $"studio{route}.png"));
                encoder.Save(stream);
            }
        }
        var view = (StudioView)body.Workspace.Content;
        Check(view.Layers.Items.Count > 1, "widgets discovered");
        double scale = view.ScaleSlider.Value;
        view.ScaleSlider.Value = scale == 1 ? .8 : 1;
        Check(view.Apply.IsEnabled, "edit enables apply");
        Click(view.Undo);
        Check(view.ScaleSlider.Value == scale && !view.Apply.IsEnabled, "undo restores controls");
        Click(view.Redo);
        int game = body.GamePicker.SelectedIndex;
        body.GamePicker.SelectedIndex = (game + 1) % 3;
        Pump();
        Check(!((StudioView)body.Workspace.Content).Apply.IsEnabled, "independent game");
        body.GamePicker.SelectedIndex = game;
        Pump();
        Check(((StudioView)body.Workspace.Content).Apply.IsEnabled, "draft restored");
        var restored = (StudioView)body.Workspace.Content;
        Click(restored.Discard);
        Check(!restored.Apply.IsEnabled, "discard changes");
        body.Navigate(2);
        body.Navigate(1);
        Check(body.Workspace.Content == restored, "reuse preview within game");
        foreach (var selected in body.GamePicker.Items)
        {
            body.GamePicker.SelectedItem = selected;
            Pump();
            Check(((StudioView)body.Workspace.Content).Layers.Items.Count > 1, "game studio loaded");
        }
        body.GamePicker.SelectedIndex = game;
        Pump();
        Click(body.SearchCommands);
        body.Query.Text = "Language";
        Check(body.Results.Items.Count > 0, "command results filter");
        body.RunCommand();
        Pump();
        Check(body.Page.IsVisible && body.Palette.Visibility == Visibility.Collapsed, "open command target");
        foreach (int palette in new[] { 1, 2, 0 })
        {
            new ClientAppearance(palette).Apply(window);
            Pump();
            Check(((SolidColorBrush)body.FindResource("Brushes.HunterPie.Accent")).Color ==
                ClientAppearance.Brush(palette, 7).Color, "switch client palette");
        }
        CheckHuntHistory(body, Pump);
        window.Width = 640;
        Pump();
        Check(body.Rail.Width.Value == 56, "compact width");
        window.Close();
        CheckChoiceStyles();
    }

    private static void CheckChoiceStyles()
    {
        var samples = new StackPanel();
        foreach (int palette in new[] { 2, 1, 0 })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var host = new Window { Content = row, Width = 620, Height = 100, Left = -10000,
                Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            new ClientAppearance(palette).Apply(host);
            host.SetResourceReference(Window.BackgroundProperty, "Brushes.HunterPie.Background.Secondary");
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(16,0,0,0);
            foreach (bool toggle in new[] { false, true })
            {
                foreach (bool? value in new bool?[] { false, true, null })
                {
                    var choice = new CheckBox { Content = value == null ? (toggle ? "Disabled" : "Partial") :
                        value.Value ? "On" : "Off", Margin = new Thickness(6), IsChecked = value ?? (toggle ? true : null),
                        IsEnabled = !toggle || value != null };
                    if (toggle) choice.SetResourceReference(FrameworkElement.StyleProperty, "Obsidian.Switch");
                    row.Children.Add(choice);
                }
            }
            host.Show();
            host.UpdateLayout();
            foreach (CheckBox choice in row.Children)
            {
                var mark = choice.Template.FindName("Mark", choice) as FrameworkElement;
                var partial = choice.Template.FindName("Partial", choice) as FrameworkElement;
                var knob = choice.Template.FindName("Knob", choice) as FrameworkElement;
                if (mark != null)
                    Check(mark.IsVisible == (choice.IsChecked == true) && partial?.IsVisible == (choice.IsChecked == null),
                        "check and partial selection marks");
                else
                    Check(knob?.HorizontalAlignment == (choice.IsChecked == true ? HorizontalAlignment.Right : HorizontalAlignment.Left),
                        "switch position tracks checked state");
                if (!choice.IsEnabled) Check(choice.Opacity < 1, "disabled switch dimmed");
            }
            if (Environment.GetEnvironmentVariable("HUNTERPIE_STUDIO") == "1")
            {
                var image = new RenderTargetBitmap(500, 84, 96, 96, PixelFormats.Pbgra32);
                image.Render(host);
                samples.Children.Add(new Image { Source = image });
            }
            host.Close();
        }
        if (samples.Children.Count > 0)
        {
            samples.Measure(new Size(500, 252));
            samples.Arrange(new Rect(0, 0, 500, 252));
            samples.UpdateLayout();
            var bitmap = new RenderTargetBitmap(500, 252, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(samples);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(AppContext.BaseDirectory, "choices.png"));
            encoder.Save(file);
        }
    }
}
