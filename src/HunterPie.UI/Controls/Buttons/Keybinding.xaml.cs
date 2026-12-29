using System;
using System.Collections.ObjectModel;
using System.Text;
using HunterPie.Core.Client;
using HunterPie.UI.Settings.ViewModels.Internal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HunterPie.UI.Controls.Buttons;

/// <summary>
/// Interaction logic for Keybinding.xaml
/// </summary>
public partial class Keybinding : UserControl
{
    public ObservableCollection<string> Keys { get; } = new();

    public string HotKey
    {
        get => (string)GetValue(HotKeyProperty);
        set => SetValue(HotKeyProperty, value);
    }

    public static readonly DependencyProperty HotKeyProperty =
        DependencyProperty.Register(nameof(HotKey), typeof(string), typeof(Keybinding));

    public Keybinding()
    {
        InitializeComponent();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftShift or Key.RightShift
            or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin)
            return;

        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }
        ToolTip = null;
        Keys.Clear();

        if (key == Key.Delete)
        {
            Keys.Add("None");
            SetCurrentValue(HotKeyProperty, "None");
            return;
        }

        var shortcutText = new StringBuilder();
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            Keys.Add("Ctrl");
            _ = shortcutText.Append("Ctrl+");
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            Keys.Add("Shift");
            _ = shortcutText.Append("Shift+");
        }

        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            Keys.Add("Alt");
            _ = shortcutText.Append("Alt+");
        }

        Keys.Add(key.ToString());
        _ = shortcutText.Append(key.ToString());
        string combo = shortcutText.ToString();
        var overlay = ClientConfig.Config.Overlay;
        if (DataContext is KeybindingPropertyViewModel vm && (
            (vm.KeyBinding != overlay.ToggleDesignMode && overlay.ToggleDesignMode.KeyCombo == combo) ||
            (vm.KeyBinding != overlay.ToggleVisibility && overlay.ToggleVisibility.KeyCombo == combo)))
        {
            OnLoaded(this, e);
            ToolTip = "⚠ " + combo;
            Keys.Add("⚠");
            return;
        }
        SetCurrentValue(HotKeyProperty, combo);
    }

    private void OnClick(object sender, EventArgs e) => Focus();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Keys.Clear();

        if (HotKey is null)
            return;

        foreach (string key in HotKey.Split("+"))
            Keys.Add(key);
    }
}