using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Domain.Enums;
using HunterPie.UI.Diagnostics;
using HunterPie.UI.Overlay.Widgets.Monster.Views;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using Microsoft.Win32;
using HunterPie.Core.Client.Configuration.Overlay.Class;
using Widgets = HunterPie.UI.Overlay.Widgets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static HunterPie.UI.Main.Views.StudioText;

namespace HunterPie.UI.Main.Views;

public partial class StudioView : UserControl
{
    private readonly LayoutDraft _draft;
    private readonly GameProcessType _game;
    private int _route;
    internal LayoutDraft Draft => _draft;
    private readonly List<Border> _nodes = [];
    private int Index => Layers.SelectedIndex;
    private bool _sync;
    private bool _gesture;
    private Point? _start;
    private Placement _origin;
    private Rect _screen;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    internal StudioView(int route, LayoutDraft draft, GameProcessType game, Action<int> details, Action edit)
    {
        _draft = draft;
        _game = game;
        _route = route;
        InitializeComponent();
        Scene.Background = Terrain;
        Scene.Children.Add(_horizontal);
        Scene.Children.Add(_vertical);
        Hud.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding("Value") { Source = ClientConfig.Config.Overlay.IsEnabled });
        Edit.Content = T(1) + "  →";
        Edit.Click += (_, _) => edit();
        LayerTitle.Text = $"{T(2)}   ·   {draft.Layers.Length}";
        Details.Content = T(5) + "  →";
        Details.Click += (_, _) => { if (Index >= 0) details(draft.Layers[Index].Tab); };
        Apply.Content = T(7);
        Discard.Content = T(8);
        Reset.Content = T(9);
        Locked.Content = T(10);
        EnabledBox.Content = T(11);
        Snap.Content = T(12);
        Save.Content = T(15);
        LoadSlot.Content = T(16);
        Backdrop.Content = T(17);
        Copy.Content = T(22);
        Slot.ItemsSource = new[] { "A", "B", "C" };
        Slot.SelectedIndex = 0;
        Save.Click += (_, _) => Preset(true);
        LoadSlot.Click += (_, _) => Preset(false);
        Backdrop.Click += (_, _) => BackgroundImage();
        Undo.Click += (_, _) => { draft.Undo(); Refresh(); };
        Redo.Click += (_, _) => { draft.Redo(); Refresh(); };
        Reset.Click += (_, _) => { draft.Reset(Index); Refresh(); };
        Discard.Click += (_, _) => { draft.Reload(); Refresh(); };
        Apply.Click += (_, _) => { draft.Apply(); Refresh(); Status.Text = "✓ " + T(7); };
        EnabledBox.Click += (_, _) => Update(draft[Index] with { Enabled = EnabledBox.IsChecked == true });
        Locked.Click += (_, _) => { draft.Layers[Index].Locked = Locked.IsChecked == true; Refresh(); };
        CenterX.Click += (_, _) => Update(draft[Index] with { X = _screen.X + (_screen.Width - DisplayWidth(_nodes[Index], draft[Index])) / 2 });
        CenterY.Click += (_, _) => Update(draft[Index] with { Y = _screen.Y + (_screen.Height - DisplayHeight(_nodes[Index], draft[Index])) / 2 });
        Copy.Click += (_, _) =>
        {
            var p = draft[Index];
            draft.Change((i, old) => old with { Scale = p.Scale, Opacity = p.Opacity });
            Refresh();
        };
        Copy.ToolTip = $"{T(13)} + {T(14)} → {T(2)}";
        foreach (var box in new[] { AxisX, AxisY })
        {
            box.LostKeyboardFocus += (_, _) => Coordinates();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Coordinates(); Focus(); } };
        }
        foreach (var slider in new[] { ScaleSlider, OpacitySlider })
        {
            slider.PreviewMouseLeftButtonDown += (_, _) => _gesture = false;
            slider.ValueChanged += (_, _) =>
            {
                if (_sync || Index < 0) return;
                Update(draft[Index] with { Scale = ScaleSlider.Value, Opacity = OpacitySlider.Value }, slider.IsMouseCaptureWithin);
            };
        }
        PreviewKeyDown += Keys;
        var screens = new[] {
            new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight),
            new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight),
            new Rect(0,0,1920,1080), new Rect(0,0,2560,1440), new Rect(0,0,3440,1440), new Rect(0,0,3840,2160)
        }.Distinct().ToArray();
        SizePicker.ItemsSource = screens.Select(s => $"{s.Width:0} × {s.Height:0}").ToArray();
        SizePicker.SelectionChanged += (_, _) =>
        {
            _screen = screens[SizePicker.SelectedIndex];
            Scene.Width = _screen.Width;
            Scene.Height = _screen.Height;
            Refresh();
        };
        SizePicker.SelectedIndex = 0;
        Viewport.SizeChanged += (_, _) => Resize();
        Zoom.ValueChanged += (_, _) => Resize();
        System.Windows.Automation.AutomationProperties.SetName(ScaleSlider, T(13));
        System.Windows.Automation.AutomationProperties.SetName(OpacitySlider, T(14));
        System.Windows.Automation.AutomationProperties.SetName(Zoom, T(25));
        Layers.ItemsSource = draft.Layers;
        for (int i = 0; i < draft.Layers.Length; i++) AddNode(i);
        Layers.SelectionChanged += (_, _) => Refresh();
        Layers.SelectedIndex = 0;
        Details.IsEnabled = Fields.IsEnabled = Index >= 0;
        _timer.Tick += (_, _) => Connection();
        IsVisibleChanged += (_, _) => _timer.IsEnabled = IsVisible && _route == 0;
        Unloaded += (_, _) => _timer.Stop();
        ShowRoute(route);
    }

    internal void ShowRoute(int route)
    {
        _route = route;
        Title.Text = T(route);
        Layers.MaxHeight = route == 2 ? 420 : 164;
        Hud.Visibility = route == 0 ? Visibility.Visible : Visibility.Collapsed;
        Edit.Visibility = route == 1 ? Visibility.Collapsed : Visibility.Visible;
        Actions.Visibility = Footer.Visibility = Fields.Visibility = route == 1 ? Visibility.Visible : Visibility.Collapsed;
        Inspector.Visibility = route == 0 ? Visibility.Collapsed : Visibility.Visible;
        _timer.IsEnabled = IsVisible && _route == 0;
        Refresh();
        if (route == 1) Focus();
    }

    private void Resize()
    {
        Viewport.HorizontalScrollBarVisibility = Viewport.VerticalScrollBarVisibility =
            Zoom.Value == 1 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Fit.Width = Math.Max(1, Viewport.ActualWidth - 2) * Zoom.Value;
        Fit.Height = Math.Max(1, Viewport.ActualHeight - 2) * Zoom.Value;
    }

    private void Connection()
    {
        var game = PerformanceLog.Current.CurrentGame;
        SizePicker.ToolTip = $"DIP  ·  {VisualTreeHelper.GetDpi(this).PixelsPerInchX:0} DPI";
        Summary.Text = (_route == 0 ? (game == "None" ? "○  " + T(21) : "●  " + game) + "     /     " : "")
            + (_draft.Dirty ? "● " + T(24) + "     /     " : "") + T(25) + "     ·     " + _game.ToString().Replace("MonsterHunter", "Monster Hunter ");
    }

    private void Coordinates()
    {
        if (Index < 0) return;
        if (double.TryParse(AxisX.Text, out var x) && double.TryParse(AxisY.Text, out var y)
            && double.IsFinite(x) && double.IsFinite(y))
            Update(_draft[Index] with { X = x, Y = y });
        else Refresh();
    }

    private void Update(Placement value, bool group = false)
    {
        var old = _draft[Index];
        _draft.Set(Index, value, group && _gesture);
        _gesture = group && (_gesture || old != _draft[Index]);
        Refresh();
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (_route != 1 || Index < 0 || e.OriginalSource is TextBox) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            if (e.Key == Key.Z) _draft.Undo(); else _draft.Redo();
            Refresh();
        }
        else if (e.Key is Key.Left or Key.Up or Key.Right or Key.Down && e.OriginalSource == this)
        {
            double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            var p = _draft[Index];
            Update(p with { X = p.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0),
                Y = p.Y + (e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0) });
        }
        else return;
        e.Handled = true;
    }

    internal static double Align(double value, double size, double limit, bool snap)
    {
        if (!snap) return Math.Round(value);
        foreach (double edge in new[] { 0, (limit - size) / 2, limit - size })
            if (Math.Abs(value - edge) <= 10) return edge;
        return Math.Round(value / 8) * 8;
    }

    // WidgetView reserves these margins outside its scaled content, even outside design mode.
    private static double DisplayWidth(Border node, Placement value) => node.ActualWidth * value.Scale + 20;
    private static double DisplayHeight(Border node, Placement value) => node.ActualHeight * value.Scale + 50;

    private void AddNode(int i)
    {
        var layer = _draft.Layers[i];
        var node = new Border { BorderThickness = new Thickness(2), Background = Brushes.Transparent,
            Child = Preview(layer), ToolTip = layer.Name, Cursor = Cursors.SizeAll };
        node.Child.IsHitTestVisible = false;
        _nodes.Add(node);
        Scene.Children.Add(node);
        node.MouseLeftButtonDown += (_, e) =>
        {
            if (_route != 1) return;
            Focus();
            Layers.SelectedIndex = i;
            Layers.ScrollIntoView(layer);
            if (layer.Locked) return;
            _start = e.GetPosition(Scene);
            _origin = _draft[i];
            _gesture = false;
            node.CaptureMouse();
        };
        node.MouseMove += (_, e) =>
        {
            if (!node.IsMouseCaptured || _start == null) return;
            var delta = e.GetPosition(Scene) - _start.Value;
            _horizontal.Width = Scene.Width;
            _vertical.Height = Scene.Height;
            Canvas.SetLeft(_vertical, Scene.Width / 2);
            Canvas.SetTop(_horizontal, Scene.Height / 2);
            _horizontal.Visibility = _vertical.Visibility = Snap.IsChecked == true ? Visibility.Visible : Visibility.Hidden;
            Update(_origin with {
                X = _screen.X + Align(_origin.X + delta.X - _screen.X, DisplayWidth(node, _origin), Scene.Width, Snap.IsChecked == true),
                Y = _screen.Y + Align(_origin.Y + delta.Y - _screen.Y, DisplayHeight(node, _origin), Scene.Height, Snap.IsChecked == true)
            }, true);
        };
        node.MouseLeftButtonUp += (_, _) => node.ReleaseMouseCapture();
        node.LostMouseCapture += (_, _) =>
        {
            _start = null;
            _horizontal.Visibility = _vertical.Visibility = Visibility.Hidden;
        };
    }

    private FrameworkElement Preview(Layer layer)
    {
        if (layer.Widget is MonsterWidgetConfig monster)
        {
            var boss = new BossMonsterViewModel(monster) { Name = layer.Name, MaxHealth = 24000, Health = 17400, IsAlive = true };
            return new MonstersView { DataContext = new MonstersViewModel(monster)
                { Monster = boss, Monsters = { boss }, VisibleMonsters = 1, MonstersCount = 1 } };
        }

        if (layer.Widget is ClockWidgetConfig clock)
            return new Widgets.Clock.Views.ClockView { DataContext = new Widgets.Clock.ViewModels.ClockViewModel(clock)
                { WorldTime = new TimeOnly(8, 36), QuestTimeLeft = TimeSpan.FromMinutes(23) } };
        if (layer.Widget is PlayerHudWidgetConfig player)
            return new Widgets.Player.Views.PlayerHudView { DataContext = new Widgets.Player.ViewModels.PlayerHudViewModel(player)
                { Name = "Hunter", Level = 12, InHuntingZone = true, Health = 126, MaxHealth = 150,
                    MaxExtendableHealth = 150, Stamina = 90, MaxStamina = 150, MaxPossibleStamina = 150 } };
        if (layer.Widget is SpecializedToolWidgetConfig tool)
            return new Widgets.SpecializedTools.Views.SpecializedToolViewV2 { DataContext =
                new Widgets.SpecializedTools.ViewModels.SpecializedToolViewModelV2(tool) { Timer = 65, MaxTimer = 90,
                    Id = layer.Key.EndsWith(".0") ? Core.Game.Enums.SpecializedToolType.GhillieMantle :
                        Core.Game.Enums.SpecializedToolType.TemporalMantle, IsVisible = true } };
        if (layer.Widget is AbnormalityWidgetConfig tray)
            return new Widgets.Abnormality.View.AbnormalityBarView { DataContext =
                new Widgets.Abnormality.ViewModel.AbnormalityBarViewModel(tray) { Abnormalities =
                    [new() { Icon = "ITEM_MIGHT", Name = layer.Name, IsBuff = true, Timer = 94, MaxTimer = 180 }] } };
        if (layer.Widget is WirebugWidgetConfig wire)
            return new Widgets.Wirebug.Views.WirebugsView { DataContext =
                new Widgets.Wirebug.ViewModels.WirebugsViewModel(wire) { IsAvailable = true,
                    Elements = { new() { IsAvailable = true }, new() { IsAvailable = true } } } };
        if (layer.Widget is DamageMeterWidgetConfig damage)
        {
            string[] colors = ["#F5BB69", "#63D3C5", "#9CAEFF", "#EF8C99"];
            var panel = new StackPanel { Width = 300 };
            for (int i = 0; i < 4; i++)
            {
                var model = new Widgets.Damage.ViewModels.PlayerViewModel(damage) { Name = $"Hunter {i + 1}",
                    Damage = 10000 - i * 2000, DPS = 75 - i * 14, IsVisible = true,
                    Bar = new(colors[i]) { Percentage = 40 - i * 10 } };
                panel.Children.Add(new Widgets.Damage.View.PlayerViewV2 { DataContext = model });
            }
            return panel;
        }

        if (layer.Widget is ActivitiesWidgetConfig activities)
            return new Widgets.Activities.Views.ActivitiesView { DataContext =
                new Widgets.Activities.ViewModels.ActivitiesViewModel(activities)
                {
                    InVisibleStage = true,
                    Activities = _game switch
                    {
                        GameProcessType.MonsterHunterWilds => new Widgets.Activities.Wilds.ViewModels.MHWildsActivitiesViewModel(new(), new(), new()),
                        GameProcessType.MonsterHunterWorld => new Widgets.Activities.World.ViewModels.MHWorldActivitiesViewModel(
                            new() { Count = 12, MaxCount = 40 }, new(), new(), new()),
                        _ => new Widgets.Activities.Rise.ViewModels.MHRiseActivitiesViewModel(new(), new(), new(), new())
                    }
                } };
        if (layer.Widget is ChatWidgetConfig chat)
            return new Widgets.Chat.Views.ChatView { DataContext = new Widgets.Chat.ViewModels.ChatViewModel(chat)
                { IsChatOpen = true, Categories = { new() { Name = layer.Name } } } };
        if (layer.Widget is ChargeBladeWidgetConfig)
            return new Widgets.Classes.Views.ChargeBladeView { DataContext = new Widgets.Classes.ViewModels.ChargeBladeViewModel
                { ChargeBuildUp = 35, ChargeMaxBuildUp = 50, Phials = { new() { IsActive = true }, new() { IsActive = true }, new() } } };
        if (layer.Widget is InsectGlaiveWidgetConfig)
            return new Widgets.Classes.Views.InsectGlaiveView { DataContext = new Widgets.Classes.ViewModels.InsectGlaiveViewModel
                { Stamina = 68, MaxStamina = 100, AttackTimer = 20, DefenseTimer = 16 } };
        if (layer.Widget is DualBladesWidgetConfig)
            return new Widgets.Classes.Views.DualBladesView { DataContext = new Widgets.Classes.ViewModels.DualBladesViewModel
                { InDemonMode = true, DemonBuildUp = 78, DemonMaxBuildUp = 100 } };
        if (layer.Widget is SwitchAxeWidgetConfig)
            return new Widgets.Classes.Views.SwitchAxeView { DataContext = new Widgets.Classes.ViewModels.SwitchAxeViewModel
                { BuildUp = 65, MaxBuildUp = 100, ChargedBuildUp = 35, MaxChargedBuildUp = 100 } };
        if (layer.Widget is LongSwordWidgetConfig)
            return new Widgets.Classes.Views.LongSwordView { DataContext = new Widgets.Classes.ViewModels.LongSwordViewModel
                { SpiritGaugeBuildUp = 60, SpiritGaugeMaxBuildUp = 100, SpiritLevel = 2, SpiritLevelTimer = 22, SpiritLevelMaxTimer = 40 } };

        // Do not start the live telemetry counters in a preview.
        var stack = new StackPanel { Width = 260 };
        stack.Children.Add(new TextBlock { Text = layer.Name, FontSize = 19, Foreground = Brushes.White });
        stack.Children.Add(new Border { Height = 6, Margin = new Thickness(0,6,0,0), CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left, Width = 196, Background = Brushes.MediumAquamarine });
        return new Border { Child = stack, Background = new SolidColorBrush(Color.FromArgb(210, 16, 18, 20)),
            Padding = new Thickness(14,10,14,10), CornerRadius = new CornerRadius(6) };
    }

    private void Refresh()
    {
        Apply.IsEnabled = Discard.IsEnabled = _draft.Dirty;
        Connection();
        Undo.IsEnabled = _draft.CanUndo;
        Redo.IsEnabled = _draft.CanRedo;
        Status.Text = _draft.Dirty ? "● " + T(24) : "";
        for (int i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            var p = _draft[i];
            Canvas.SetLeft(node, p.X - _screen.X + 10);
            Canvas.SetTop(node, p.Y - _screen.Y + 40);
            bool selected = Index == i && _route != 0;
            Panel.SetZIndex(node, selected ? 1 : 0);
            node.BorderBrush = selected ? Brushes.Goldenrod : Brushes.Transparent;
            if (node.RenderTransform is not ScaleTransform scale || scale.ScaleX != p.Scale)
                node.RenderTransform = new ScaleTransform(p.Scale, p.Scale);
            node.Opacity = p.Enabled && _draft.Layers[i].Widget.Initialize.Value ? p.Opacity : selected ? 0.45 : 0;
            node.Visibility = Visibility.Visible;
            node.IsHitTestVisible = _route == 1 && node.Opacity > 0;
            if (_route == 2)
            {
                node.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
                node.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double zoom = Math.Min(2.5, Scene.Width * .7 / Math.Max(1, node.DesiredSize.Width));
                Canvas.SetLeft(node, (Scene.Width - node.DesiredSize.Width * zoom) / 2);
                Canvas.SetTop(node, (Scene.Height - node.DesiredSize.Height * zoom) / 2);
                node.RenderTransform = new ScaleTransform(zoom, zoom);
            }
        }
        if (Index < 0) return;
        _sync = true;
        var layer = _draft.Layers[Index];
        var current = _draft[Index];
        LayerTitle.Text = layer.Name + (layer.Widget.Initialize.Value ? "" : "   ⚠");
        LayerTitle.ToolTip = layer.Widget.Initialize.Value ? layer.Name : "⚠  " + T(5) + " → Initialize";
        Locked.IsChecked = layer.Locked;
        EnabledBox.IsChecked = current.Enabled;
        ScaleSlider.IsEnabled = OpacitySlider.IsEnabled = AxisX.IsEnabled = AxisY.IsEnabled =
            EnabledBox.IsEnabled = CenterX.IsEnabled = CenterY.IsEnabled = Reset.IsEnabled = !layer.Locked;
        EnabledBox.IsEnabled = !layer.Locked && layer.Widget.Initialize.Value;
        AxisX.Text = current.X.ToString();
        AxisY.Text = current.Y.ToString();
        ScaleSlider.Minimum = layer.Widget.Scale.Min;
        ScaleSlider.Maximum = layer.Widget.Scale.Max;
        ScaleSlider.Value = current.Scale;
        ScaleText.Text = $"{T(13)}     {current.Scale:P0}";
        OpacitySlider.Minimum = layer.Widget.Opacity.Min;
        OpacitySlider.Maximum = layer.Widget.Opacity.Max;
        OpacitySlider.Value = current.Opacity;
        OpacityText.Text = $"{T(14)}     {current.Opacity:P0}";
        _sync = false;
    }

    private void Preset(bool save)
    {
        string file = ClientInfo.GetPathFor($"Layout.v1.{_game}.{Slot.SelectedIndex}.json");
        try
        {
            if (save)
            {
                var data = Enumerable.Range(0, _draft.Layers.Length).ToDictionary(i => _draft.Layers[i].Key, i => _draft[i]);
                File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data));
                File.Move(file + ".tmp", file, true);
            }
            else
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, Placement>>(File.ReadAllText(file));
                if (data == null) throw new JsonException();
                _draft.Change((i, p) => data.GetValueOrDefault(_draft.Layers[i].Key, p));
                Refresh();
            }
            Status.Text = "✓ " + T(save ? 15 : 16) + " " + Slot.SelectedItem;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Status.Text = "⚠ " + e.GetType().Name;
        }
    }

    private readonly Border _horizontal = new() { Height = 2, Background = Brushes.Goldenrod, Visibility = Visibility.Hidden };
    private readonly Border _vertical = new() { Width = 2, Background = Brushes.Goldenrod, Visibility = Visibility.Hidden };

    private static readonly DrawingBrush Terrain = MakeTerrain();

    // A static, resolution-independent reference scene. No game assets, image files or render loop.
    private static DrawingBrush MakeTerrain()
    {
        var scene = new DrawingGroup();
        using (var dc = scene.Open())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(29, 44, 57), Color.FromRgb(157, 142, 108), 90),
                null, new Rect(0, 0, 1600, 900));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(224, 198, 145)), null, new Point(678, 348), 96, 96);
            var rng = new Random(81);
            for (int ridge = 0; ridge < 5; ridge++)
            {
                int shade = 78 - ridge * 15;
                var brush = new SolidColorBrush(Color.FromRgb((byte)shade, (byte)(shade + 14), (byte)(shade + 20)));
                var geometry = new StreamGeometry();
                using (var line = geometry.Open())
                {
                    line.BeginFigure(new Point(0, 900), true, true);
                    for (int x = 0; x <= 1600; x += 4)
                    {
                        double y = 322 + ridge * 111 + 94 * Math.Sin(x * .005 + ridge * 2)
                            + 37 * Math.Cos(x * .018 + ridge) + 12 * Math.Sin(x * .063) + rng.Next(10);
                        line.LineTo(new Point(x, y), false, false);
                        if (ridge >= 2 && x % 16 == 0)
                        {
                            double h = rng.Next(5, 18) * ridge;
                            line.LineTo(new Point(x + 6, y - h), false, false);
                            line.LineTo(new Point(x + 12, y), false, false);
                        }
                    }
                    line.LineTo(new Point(1600, 900), false, false);
                }
                dc.DrawGeometry(brush, null, geometry);
            }
        }
        var result = new DrawingBrush(scene) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0,0,1600,900) };
        result.Freeze();
        return result;
    }

    private void BackgroundImage()
    {
        var dialog = new OpenFileDialog { Filter = "PNG / JPEG|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            using var stream = dialog.OpenFile();
            BitmapImage bitmap = new();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.DecodePixelWidth = 1920;
            bitmap.EndInit();
            Scene.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            Status.Text = "⚠ " + T(17);
        }
    }
}
