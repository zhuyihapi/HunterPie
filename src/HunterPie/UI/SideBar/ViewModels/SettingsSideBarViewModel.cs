using HunterPie.Core.Client;
using HunterPie.Features.Settings.Factory;
using HunterPie.Features.Settings.ViewModels;
using HunterPie.UI.Architecture;
using HunterPie.UI.Navigation;
using System;
using System.Threading.Tasks;

namespace HunterPie.UI.SideBar.ViewModels;

internal class SettingsSideBarViewModel : ViewModel, ISideBarViewModel
{
    private readonly IBodyNavigator _bodyNavigator;
    private readonly SettingsFactory _settingsFactory;

    public Type Type => typeof(SettingsViewModel);

    public string Label => "//Strings/Client/Tabs/Tab[@Id='SETTINGS_STRING']";

    public string Icon => "ICON_SETTINGS";

    public bool IsAvailable => true;

    public bool IsSelected { get; set => SetValue(ref field, value); }

    public SettingsSideBarViewModel(
        IBodyNavigator bodyNavigator,
        SettingsFactory settingsFactory)
    {
        _bodyNavigator = bodyNavigator;
        _settingsFactory = settingsFactory;
    }

    internal SettingsViewModel Current => _settingsFactory.CreateFull(ClientConfig.Config.Client.LastConfiguredGame);

    public Task ExecuteAsync()
    {
        _bodyNavigator.Navigate(Current);
        return Task.CompletedTask;
    }
}
