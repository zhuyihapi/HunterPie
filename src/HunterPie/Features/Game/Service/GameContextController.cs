using HunterPie.Core.Architecture.Events;
using HunterPie.Core.Client;
using HunterPie.Core.Domain.Process.Entity;
using HunterPie.Core.Domain.Process.Events;
using HunterPie.Core.Domain.Process.Service;
using HunterPie.Core.Game;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.Domain.Interfaces;
using HunterPie.Features.Overlay.Services;
using HunterPie.Features.Overlay.Widgets;
using HunterPie.Features.Scan.Service;
using HunterPie.Integrations.Services;
using HunterPie.UI.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace HunterPie.Features.Game.Service;

internal sealed class GameContextController(
    Dispatcher dispatcher,
    IProcessWatcherService watcher,
    IGameContextService contexts,
    IControllableScanService scans,
    OverlayManager overlay,
    WidgetInitializers widgets,
    IContextInitializer[] initializers) : IAsyncDisposable
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly object _gate = new();
    private bool _subscribed;
    private bool _disposed;
    private TaskCompletionSource? _exit;
    private Task _completion = Task.CompletedTask;

    internal Task Completion { get { lock (_gate) return _completion; } }
    internal Action RequestShutdown { get; init; } = App.RequestShutdown;

    public void Subscribe()
    {
        lock (_gate)
        {
            if (_subscribed || _disposed)
                return;

            _subscribed = true;
            watcher.ProcessStart += OnProcessStart;
            watcher.ProcessExit += OnProcessExit;
        }
    }

    private void OnProcessStart(object? sender, ProcessEventArgs e)
    {
        lock (_gate)
        {
            if (_disposed || _exit != null)
                return;

            // Capture the predecessor and stop signal before posting to the UI.
            // An exit may arrive before the dispatcher even begins this attach.
            Task previous = _completion;
            var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _exit = exit;
            _completion = dispatcher.InvokeAsync(() => RunAsync(previous, e.Game, exit.Task)).Task.Unwrap();
        }
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed || _exit == null)
                return;

            _exit.TrySetResult();
            _exit = null;
            _completion = AfterExitAsync(_completion);
        }
    }

    private async Task AfterExitAsync(Task cleanup)
    {
        await cleanup.ConfigureAwait(false);
        await dispatcher.InvokeAsync(() =>
        {
            lock (_gate)
                if (!_disposed && _exit == null && ClientConfig.Config.Client.ShouldShutdownOnGameExit)
                    RequestShutdown();
        });
    }

    private async Task RunAsync(Task previous, IGameProcess process, Task exit)
    {
        await previous;
        if (exit.IsCompleted)
            return;

        using var cancellation = new CancellationTokenSource();
        using var events = SmartEventsTracker.BeginScope();
        var acquired = new Stack<IDisposable>();
        Context? context = null;
        try
        {
            context = await Task.Run(() => contexts.Get(process));
            if (exit.IsCompleted)
                return;
            PerformanceLog.Current.SetGame(process.Type, context.Game);
            overlay.Setup(context, exit);
            foreach (IContextInitializer initializer in initializers)
            {
                if (exit.IsCompleted)
                    return;
                if (initializer is IDisposable resource)
                    acquired.Push(resource);
                await Task.Run(() => initializer.InitializeAsync(context));
            }

            if (exit.IsCompleted)
                return;
            await widgets.InitializeAsync(context, exit);
            lock (_gate)
            {
                if (exit.IsCompleted)
                    return;
                scans.Start(cancellation.Token);
            }
            await exit;
        }
        catch (Exception error)
        {
            _logger.Error(error.ToString());
        }
        finally
        {
            await _logger.CatchAndLogAsync(cancellation.CancelAsync);
            await _logger.CatchAndLogAsync(scans.DrainAsync);
            _logger.CatchAndLog(overlay.Detach);
            _logger.CatchAndLog(widgets.Unload);
            _logger.CatchAndLog(overlay.Dispose);
            while (acquired.TryPop(out IDisposable? resource))
                _logger.CatchAndLog(resource.Dispose);
            PerformanceLog.Current.SetGame(null);
            if (context != null)
                _logger.CatchAndLog(context.Dispose);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (_subscribed)
                {
                    watcher.ProcessStart -= OnProcessStart;
                    watcher.ProcessExit -= OnProcessExit;
                }
                _exit?.TrySetResult();
                _exit = null;
            }
            return new ValueTask(_completion);
        }
    }
}
