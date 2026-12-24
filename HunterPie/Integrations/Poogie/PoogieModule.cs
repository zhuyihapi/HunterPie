using HunterPie.DI;
using HunterPie.DI.Module;
using HunterPie.Integrations.Poogie.Common;
using HunterPie.Integrations.Poogie.Notification;
using HunterPie.Integrations.Poogie.Patch;

namespace HunterPie.Integrations.Poogie;

internal class PoogieModule : IDependencyModule
{
    public void Register(IDependencyRegistry registry)
    {
        registry
            .WithFactory<PoogieConnector>()
            .WithFactory<PoogieNotificationConnector>()
            .WithFactory<PoogiePatchConnector>();
    }
}