using HunterPie.Core.Client;
using HunterPie.Core.Domain.Process.Internal;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.Features.Game.Service;
using HunterPie.UI.Main.Navigators;
using System;
using System.Threading.Tasks;

namespace HunterPie;

internal sealed class MainApplication : IAsyncDisposable
{
    private readonly Func<Task> _setup;
    private readonly GameContextController _sessions;
    private readonly IControllableWatcherService _watcher;
    private readonly Action _save;

    public MainApplication(NavigatorController navigation, GameContextController sessions, IControllableWatcherService watcher)
        : this(navigation.SetupAsync, sessions, watcher, () => ConfigManager.SaveAll()) { }

    internal MainApplication(Func<Task> setup, GameContextController sessions, IControllableWatcherService watcher, Action save)
    {
        _setup = setup;
        _sessions = sessions;
        _watcher = watcher;
        _save = save;
    }

    private readonly ILogger _logger = LoggerFactory.Create();
    private Task? _startup;
    private Task? _shutdown;

    public Task Start() => _startup ??= StartAsync();

    private async Task StartAsync()
    {
        if (_shutdown != null)
            return;
        await _setup();
        if (_shutdown != null)
            return;
        _sessions.Subscribe();
        _watcher.Start(() => _sessions.Completion);
    }

    public ValueTask DisposeAsync() => new(_shutdown ??= StopAsync());

    private async Task StopAsync()
    {
        Task session = _sessions.DisposeAsync().AsTask();
        await _logger.CatchAndLogAsync(() => _watcher.DisposeAsync().AsTask());
        await _logger.CatchAndLogAsync(() => session);
        _logger.CatchAndLog(_save);
    }
}
