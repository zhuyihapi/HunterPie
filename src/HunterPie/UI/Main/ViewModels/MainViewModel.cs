using HunterPie.UI.Architecture;
using HunterPie.UI.Header.ViewModels;

namespace HunterPie.UI.Main.ViewModels;

internal class MainViewModel(HeaderViewModel headerViewModel, MainBodyViewModel body) : ViewModel
{
    public HeaderViewModel HeaderViewModel { get; } = headerViewModel;
    public MainBodyViewModel ContentViewModel { get; } = body;
}