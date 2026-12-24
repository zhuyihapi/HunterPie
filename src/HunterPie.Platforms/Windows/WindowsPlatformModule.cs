using HunterPie.DI;
using HunterPie.DI.Module;
using HunterPie.Platforms.Windows.Logging;
using HunterPie.Platforms.Windows.Process;

namespace HunterPie.Platforms.Windows;

internal class WindowsPlatformModule : IDependencyModule
{
    public void Register(IDependencyRegistry registry)
    {
        registry
            .WithSingle<WindowsProcessWatcher>()
            .WithSingle<WindowsNativeLogWriter>();
    }
}