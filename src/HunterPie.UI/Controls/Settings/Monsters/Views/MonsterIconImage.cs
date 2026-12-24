using HunterPie.UI.Controls.Settings.Monsters.ViewModels;
using System.Windows;

namespace HunterPie.UI.Controls.Settings.Monsters.Views;

public sealed class MonsterIconImage : System.Windows.Controls.Image
{
    public MonsterIconImage()
    {
        IsVisibleChanged += FetchIfVisible;
        DataContextChanged += FetchIfVisible;
    }

    private void FetchIfVisible(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (IsVisible && DataContext is MonsterConfigurationViewModel { Icon: null } monster)
            monster.FetchIcon();
    }
}
