using HunterPie.UI.Architecture;
using System.Collections.Generic;

namespace HunterPie.UI.SideBar.ViewModels;

internal class SideBarViewModel(
    SettingsSideBarViewModel settings,
    ConsoleSideBarViewModel console,
    ThemeSideBarViewModel theme) : ViewModel
{
    public IReadOnlyList<ISideBarViewModel> Elements { get; } = [settings, console, theme];
}
