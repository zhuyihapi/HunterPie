using HunterPie.UI.Main.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace HunterPie.UI.Main.Views;

/// <summary>
/// Interaction logic for MainBodyView.xaml
/// </summary>
public partial class MainBodyView : UserControl
{
    public MainBodyView()
    {
        InitializeComponent();
        SetupStudio();
        Query.TextChanged += (_, _) => FilterCommands();
        Results.MouseDoubleClick += (_, _) => RunCommand();
        Palette.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) RunCommand();
            else if (e.Key == System.Windows.Input.Key.Down && Results.SelectedIndex + 1 < Results.Items.Count) Results.SelectedIndex++;
            else if (e.Key == System.Windows.Input.Key.Up && Results.SelectedIndex > 0) Results.SelectedIndex--;
            else return;
            if (Results.SelectedItem != null) Results.ScrollIntoView(Results.SelectedItem);
            e.Handled = true;
        };
        SizeChanged += (_, _) => ResizeRail();
        PreviewKeyDown += (_, e) =>
        {
            if (System.Windows.Input.Keyboard.FocusedElement is Controls.Buttons.Keybinding) return;
            if (e.Key == System.Windows.Input.Key.B && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                ToggleRail(this, e);
                e.Handled = true;
            }
        };
    }

    private bool _compact;

    private void ResizeRail() => Rail.Width = new GridLength(_compact || ActualWidth < 900 ? 56 : 196);

    private void ToggleRail(object sender, RoutedEventArgs e)
    {
        _compact = !_compact;
        ResizeRail();
    }

    private void OnLaunchButtonClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainBodyViewModel vm)
            return;

        vm.LaunchGame();
    }
}
