using System.Windows.Controls;
using System.Windows;
using System.Windows.Media;
using HunterPie.UI.Main.Views;
using static HunterPie.UI.Main.Views.StudioText;

namespace HunterPie.Features.Theme.Views;

/// <summary>
/// Interaction logic for ThemeHomeView.xaml
/// </summary>
public partial class ThemeHomeView : UserControl
{
    public ThemeHomeView()
    {
        InitializeComponent();
        Heading.Text = T(3);
        Compact.Content = T(18);
        Motion.Content = T(19);
        Fonts.ItemsSource = ClientAppearance.Fonts;
        var prefs = ClientAppearance.Current;
        Fonts.SelectedIndex = prefs.Font;
        Compact.IsChecked = prefs.Compact;
        Motion.IsChecked = prefs.Motion;
        void Change(int palette)
        {
            var next = new ClientAppearance(palette, Fonts.SelectedIndex, Compact.IsChecked == true, Motion.IsChecked == true);
            next.Apply(Window.GetWindow(this));
            Feedback.Text = next.Save() ? "✓ " + T(15) : "⚠ " + T(15);
        }
        foreach (var (name, index) in new[] { ("Obsidian", 0), ("Graphite", 1), ("Ivory", 2) })
        {
            var button = new Button { Content = name, FontSize = 16, Margin = new Thickness(4),
                Background = ClientAppearance.Brush(index, 1), Foreground = ClientAppearance.Brush(index, 7) };
            button.SetResourceReference(StyleProperty, "Obsidian.Action");
            button.Click += (_, _) => Change(index);
            Swatches.Children.Add(button);
        }
        Fonts.SelectionChanged += (_, _) => Change(ClientAppearance.Current.Palette);
        Compact.Click += (_, _) => Change(ClientAppearance.Current.Palette);
        Motion.Click += (_, _) => Change(ClientAppearance.Current.Palette);
    }
}