using HunterPie.Domain.Interfaces;
using HunterPie.Features.Settings.ViewModels;
using HunterPie.Features.Settings.Views;
using HunterPie.Features.Theme.ViewModels;
using HunterPie.Features.Theme.Views;
using HunterPie.UI.Controls.Settings.Abnormality.ViewModels;
using HunterPie.UI.Controls.Settings.Abnormality.Views;
using HunterPie.UI.Controls.Settings.Monsters.ViewModels;
using HunterPie.UI.Controls.Settings.Monsters.Views;
using HunterPie.UI.Home.ViewModels;
using HunterPie.UI.Home.Views;
using HunterPie.UI.Logging.ViewModels;
using HunterPie.UI.Logging.Views;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.Main.Views;
using HunterPie.UI.Navigation;
using System.Threading.Tasks;

namespace HunterPie.Internal.Initializers;

internal class NavigationTemplatesInitializer : IInitializer
{
    public Task Init()
    {
        NavigationProvider.Bind<MainBodyView, MainBodyViewModel>();
        NavigationProvider.Bind<HomeView, HomeViewModel>();

        NavigationProvider.Bind<ConsoleView, ConsoleViewModel>();
        NavigationProvider.Bind<SettingsView, SettingsViewModel>();
        NavigationProvider.Bind<AbnormalityWidgetSettingsView, AbnormalityWidgetSettingsViewModel>();
        NavigationProvider.Bind<MonsterConfigurationsView, MonsterConfigurationsViewModel>();
        NavigationProvider.Bind<ThemeHomeView, ThemeHomeViewModel>();

        return Task.CompletedTask;
    }
}