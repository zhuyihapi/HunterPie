using HunterPie.Core.Game;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.UI.Architecture.Overlay;
using HunterPie.UI.Overlay;
using HunterPie.UI.Overlay.Service;
using HunterPie.UI.Overlay.Views;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HunterPie.Features.Overlay.Widgets;

internal class WidgetInitializers(IWidgetInitializer[] initializers)
{
    private static readonly ILogger Logger = LoggerFactory.Create();
    private readonly Stack<IWidgetInitializer> _loaded = new();

    public async Task InitializeAsync(Context context, Task exit)
    {
        foreach (IWidgetInitializer initializer in initializers)
        {
            if (exit.IsCompleted)
                return;
            if (!initializer.SupportedGames.HasFlag(context.Process.Type))
                continue;

            try
            {
                await initializer.LoadAsync(context);
                _loaded.Push(initializer);
            }
            catch (Exception error)
            {
                // A partial load can already own views and handlers. Roll back
                // just this widget and try it again only on the next attachment.
                Logger.Error($"Failed to load {initializer.GetType().Name}: {error}");
                Logger.CatchAndLog(initializer.Unload);
            }
        }
    }

    public void Unload()
    {
        while (_loaded.TryPop(out IWidgetInitializer? initializer))
            Logger.CatchAndLog(initializer.Unload);
    }

    internal static void Release(IOverlay overlay, IContextHandler? handler, WidgetView? view)
    {
        if (handler != null)
            Logger.CatchAndLog(handler.UnhookEvents);
        Logger.CatchAndLog(() => overlay.Unregister(view));
    }
}
