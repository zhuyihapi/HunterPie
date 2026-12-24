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
    }

    private void OnLaunchButtonClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainBodyViewModel vm)
            return;

        vm.LaunchGame();
    }
}
