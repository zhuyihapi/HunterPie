using HunterPie.Core.Analytics;
using HunterPie.Core.Client;
using HunterPie.Core.Domain.Process.Internal;
using HunterPie.Features.Game.Service;
using HunterPie.UI.Main.Navigators;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace HunterPie;

internal class MainApplication(
    NavigatorController navigatorController,
    GameContextController gameContextController,
    IControllableWatcherService controllableWatcherService) : IDisposable
{
    public async Task Start()
    {
        gameContextController.Subscribe();
        await navigatorController.SetupAsync();
        controllableWatcherService.Start();
    }

    public void Dispose() => ConfigManager.SaveAll();
}
