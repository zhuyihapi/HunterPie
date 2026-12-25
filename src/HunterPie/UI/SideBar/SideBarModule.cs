using HunterPie.DI;
using HunterPie.DI.Module;
using HunterPie.UI.SideBar.ViewModels;

namespace HunterPie.UI.SideBar;

internal class SideBarModule : IDependencyModule
{
    public void Register(IDependencyRegistry registry)
    {
        registry
            .WithSingle<ConsoleSideBarViewModel>()
            .WithSingle<SettingsSideBarViewModel>()
            .WithSingle<ThemeSideBarViewModel>()
            .WithSingle<SideBarViewModel>();
    }
}