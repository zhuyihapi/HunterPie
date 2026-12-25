using HunterPie.UI.Main.ViewModels;
using System.Threading.Tasks;

namespace HunterPie.UI.Main.Navigators;

internal class NavigatorController(MainBodyNavigator navigator, MainBodyViewModel body)
{
    private Task? _startup;

    public Task SetupAsync() => _startup ??= OpenSettingsAsync();

    private Task OpenSettingsAsync()
    {
        // The sidebar buttons depend on the navigator, so attach the shell after DI constructs them.
        navigator.Attach(body);
        return body.SideBarViewModel.Elements[0].ExecuteAsync();
    }
}
