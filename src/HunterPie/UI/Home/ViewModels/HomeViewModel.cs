using HunterPie.UI.Architecture;
using System.Collections.ObjectModel;

namespace HunterPie.UI.Home.ViewModels;

internal class HomeViewModel(
    ObservableCollection<SupportedGameViewModel> supportedGames,
    ObservableCollection<HomeCallToActionViewModel> quickActions
    ) : ViewModel
{
    public ObservableCollection<SupportedGameViewModel> SupportedGames { get; } = supportedGames;

    public ObservableCollection<HomeCallToActionViewModel> QuickActions { get; } = quickActions;
}