using HunterPie.Core.Client;
using HunterPie.Features.Statistics;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Settings;
using HunterPie.Core.Domain.Enums;
using HunterPie.UI.Diagnostics;
using HunterPie.Features.Settings.ViewModels;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.Settings.ViewModels;
using HunterPie.UI.SideBar.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static HunterPie.UI.Main.Views.StudioText;

namespace HunterPie.UI.Main.Views;

public partial class MainBodyView
{
    private readonly Dictionary<object, LayoutDraft> _drafts = new();
    private int _route;
    private MainBodyViewModel Body => (MainBodyViewModel)DataContext;
    private SettingsViewModel Settings => ((SettingsSideBarViewModel)Body.SideBarViewModel.Elements[0]).Current;

    private void SetupStudio()
    {
        string[] glyphs = ["\uE80F", "\uE7C5", "\uECA5", "\uE790", "\uE9D9", "\uE713", "\uE81C"];
        string Destination(int i) => i == 6 ? HuntHistoryView.Label : T(i);
        for (int i = 0; i < glyphs.Length; i++)
        {
            int index = i;
            var row = new DockPanel { ClipToBounds = true };
            row.Children.Add(new TextBlock { Text = glyphs[i], Width = 42, TextAlignment = TextAlignment.Center,
                FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = Destination(i), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14, Margin = new Thickness(4,0,6,0) });
            var button = new Button { Content = row, Height = 40, Margin = new Thickness(6,2,6,2), ToolTip = Destination(i) };
            button.SetResourceReference(StyleProperty, "Obsidian.Navigation");
            System.Windows.Automation.AutomationProperties.SetName(button, Destination(i));
            button.Click += (_, _) => Navigate(index);
            if (i == 6) WorkspaceLinks.Children.Insert(1, button);
            else WorkspaceLinks.Children.Add(button);
            button.CommandParameter = index;
        }

        SearchCommands.Content = T(6) + "                         Ctrl + K";
        SearchCommands.Click += (_, _) => Commands();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is Controls.Buttons.Keybinding) return;
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Commands();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && Palette.Visibility == Visibility.Visible)
            {
                ClosePalette();
                e.Handled = true;
            }
        };
        GamePicker.SelectionChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            Dispatcher.InvokeAsync(() =>
            {
                ClosePalette();
                if (_route < 3 || _route is 5 or 6) Navigate(_route);
            });
        };
        Unloaded += (_, _) => PerformanceLog.Current.GameAttached -= GameAttached;
        Loaded += (_, _) =>
        {
            PerformanceLog.Current.GameAttached += GameAttached;
            if (Enum.TryParse<GameProcessType>(PerformanceLog.Current.CurrentGame, out var game))
                GameAttached(this, game);
            ClientAppearance.Current.Apply(Window.GetWindow(this));
            if (DataContext is MainBodyViewModel && Workspace.Content == null && _route == 0)
                Navigate(0);
        };
    }

    private void GameAttached(object? sender, GameProcessType game)
    {
        if (game is GameProcessType.MonsterHunterWorld or GameProcessType.MonsterHunterRise or GameProcessType.MonsterHunterWilds)
            Dispatcher.InvokeAsync(() =>
            {
                if (IsLoaded && PerformanceLog.Current.CurrentGame == game.ToString())
                    ClientConfig.Config.Client.LastConfiguredGame.Value = game;
            });
    }

    private LayoutDraft Draft(SettingsViewModel settings)
    {
        List<Layer> layers = [];
        foreach (var tab in settings.Categories.OfType<ConfigurationCategoryTab>())
        {
            int index = settings.Categories.IndexOf(tab);
            var category = tab.Category;
            if (category.Source is IWidgetSettings widget)
            {
                string key = widget.GetType().Name;
                int n = layers.Count(l => l.Key.StartsWith(key + "."));
                layers.Add(new($"{key}.{n}", category.Name + (n > 0 ? $" {n + 1}" : ""), index, widget));
            }
            if (category.Source is AbnormalityTrayConfig trays)
            {
                int n = 0;
                foreach (var tray in trays.Trays.Trays)
                    layers.Add(new($"Tray.{n++}", tray.Name.Value, index, tray));
            }
        }
        var game = settings.SelectedGameConfiguration.Value;
        if (!_drafts.TryGetValue(game, out var draft) || !draft.Layers.SequenceEqual(layers))
            _drafts[game] = draft = new(layers.ToArray());
        else if (!draft.Dirty) draft.Reload();
        return draft;
    }

    internal async void Navigate(int route, int? tab = null, string? query = null)
    {
        _route = route;
        foreach (Button link in WorkspaceLinks.Children)
            link.Tag = Equals(link.CommandParameter, route);
        Workspace.Visibility = route < 3 || route == 6 ? Visibility.Visible : Visibility.Collapsed;
        Page.Visibility = route < 3 || route == 6 ? Visibility.Collapsed : Visibility.Visible;
        if (route == 6)
        {
            Workspace.Content = new HuntHistoryView(ClientConfig.Config.Client.LastConfiguredGame.Value);
            return;
        }
        if (Workspace.Content is HuntHistoryView) Workspace.Content = null;
        if (route < 3)
        {
            var settings = Settings;
            var draft = Draft(settings);
            if (Workspace.Content is StudioView studio && studio.Draft == draft)
                studio.ShowRoute(route);
            else
                Workspace.Content = new StudioView(route, draft, settings.SelectedGameConfiguration.Value,
                    i => Navigate(5, i), () => Navigate(1));
            return;
        }

        await Body.SideBarViewModel.Elements[5 - route].ExecuteAsync();
        if (route == 5 && Body.NavigationViewModel is SettingsViewModel vm)
        {
            vm.ChangeSettingsGroup();
            if (tab != null) vm.CurrentTabIndex = tab.Value;
            else if (vm.CurrentTabIndex < 0 || vm.Categories[vm.CurrentTabIndex] is not ConfigurationCategoryTab)
                vm.CurrentTabIndex = vm.Categories.IndexOf(vm.Categories.OfType<ConfigurationCategoryTab>().First());
            if (tab != null)
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_route == 5 && FindSettings(Page) is { } view) view.SetQuery(query ?? "");
                }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private static HunterPie.Features.Settings.Views.SettingsView? FindSettings(DependencyObject parent)
    {
        if (parent is HunterPie.Features.Settings.Views.SettingsView page) return page;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindSettings(VisualTreeHelper.GetChild(parent, i)) is { } view) return view;
        return null;
    }

    private sealed record Command(string Title, Action Run)
    {
        public override string ToString() => Title;
    }

    private void ClosePalette()
    {
        Palette.Tag = null;
        Palette.Visibility = Visibility.Collapsed;
        Results.ItemsSource = null;
        SearchCommands.Focus();
    }

    private void Commands()
    {
        var entries = Enumerable.Range(0, 6).Select(i => new Command(T(i), () => Navigate(i))).ToList();
        entries.Insert(1, new Command(HuntHistoryView.Label, () => Navigate(6)));
        var settings = Settings;
        foreach (var tab in settings.Categories.OfType<ConfigurationCategoryTab>())
        {
            int index = settings.Categories.IndexOf(tab);
            entries.Add(new(tab.Category.Name, () => Navigate(5, index)));
            foreach (var p in tab.Category.Groups.SelectMany(g => g.Properties).OfType<ConfigurationPropertyViewModel>())
            {
                var prerequisites = p.Conditions.Select(c => tab.Category.Groups.SelectMany(g => g.Properties)
                    .OfType<ConfigurationPropertyViewModel>().FirstOrDefault(row => ReferenceEquals(row.Source, c.Property))?.Name)
                    .Where(name => name != null).Distinct().ToArray();
                string path = string.Join(" → ", prerequisites.Append(p.Name));
                entries.Add(new(tab.Category.Name + "    /    " + path,
                    () => Navigate(5, index, prerequisites.Length == 0 ? p.Name : null)));
            }
        }
        Palette.Tag = entries;
        Palette.Visibility = Visibility.Visible;
        Query.Clear();
        FilterCommands();
        Query.Focus();
    }

    private void FilterCommands()
    {
        if (Palette.Tag is not List<Command> entries) return;
        Results.ItemsSource = entries.Where(c => c.Title.Contains(Query.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Take(60);
        Results.SelectedIndex = 0;
    }

    internal void RunCommand()
    {
        if (Results.SelectedItem is not Command selected) return;
        ClosePalette();
        selected.Run();
    }
}
