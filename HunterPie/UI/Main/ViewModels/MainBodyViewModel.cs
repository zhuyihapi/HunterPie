using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Internal;
using HunterPie.UI.Architecture;
using HunterPie.UI.SideBar.ViewModels;
using System.Collections.ObjectModel;

namespace HunterPie.UI.Main.ViewModels;

internal class MainBodyViewModel(
    SideBarViewModel sideBarViewModel) : ViewModel
{

    public SideBarViewModel SideBarViewModel { get; init; } = sideBarViewModel;
    public ViewModel? NavigationViewModel { get; set => SetValue(ref field, value); }

    public Observable<GameType> SelectedGame => ClientConfig.Config.Client.DefaultGameType;

    public ObservableCollection<GameType> Games { get; } = new() { GameType.Rise, GameType.World, GameType.Wilds };

    public void LaunchGame()
    {
        Steam.RunGameBy(SelectedGame.Value);
    }
}
