using HunterPie.DI;
using HunterPie.UI.SideBar.ViewModels;

namespace HunterPie.Domain.Sidebar;

internal static class SideBarProvider
{
    public static ISideBarCollection Get(IDependencyRegistry dependency) =>
        new SimpleSideBarBuilder()
            .WithButton(dependency.Get<SettingsSideBarViewModel>())
            .WithButton(dependency.Get<ConsoleSideBarViewModel>())
            .WithButton(dependency.Get<ThemeSideBarViewModel>())
            .Build();
}