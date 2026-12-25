using HunterPie.Core.Address.Map;
using HunterPie.Core.Domain.Interfaces;
using HunterPie.Core.Domain.Process;
using HunterPie.Core.Domain.Process.Events;
using HunterPie.Core.Domain.Process.Exceptions;
using HunterPie.Core.Domain.Process.Internal;
using HunterPie.Core.Domain.Process.Service;
using HunterPie.Core.Extensions;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.Platforms.Windows.Api.Kernel;
using HunterPie.Platforms.Windows.Memory;
using System.ComponentModel;
using SystemProcess = System.Diagnostics.Process;

namespace HunterPie.Platforms.Windows.Process;

internal class WindowsProcessWatcher : IControllableWatcherService, IEventDispatcher
{
    private const int ErrorAccessDenied = 5;
    private readonly ILogger _logger = LoggerFactory.Create();

    private readonly PeriodicTimer _timer = new(TimeSpan.FromMilliseconds(150));
    private Task? _worker;
    private volatile bool _stopping;
    private readonly IProcessAttachStrategy[] _strategies;
    private readonly HashSet<string> _failedProcesses = new();

    public WindowsProcessWatcher(IProcessAttachStrategy[] strategies)
    {
        _strategies = strategies;
        Discover = FindAndAttach;
    }

    internal Func<IProcessAttachStrategy, IWatchedProcess?> Discover { get; init; }

    public IWatchedProcess? CurrentProcess
    {
        get;
        private set
        {
            if (value == field)
                return;

            field = value;

            if (value is { })
                this.Dispatch(
                    toDispatch: ProcessStart,
                    data: new ProcessEventArgs
                    {
                        Game = value
                    });
            else if (!_stopping)
                this.Dispatch(
                    toDispatch: ProcessExit,
                    data: EventArgs.Empty);
        }
    }

    public event EventHandler<ProcessEventArgs>? ProcessStart;
    public event EventHandler<EventArgs>? ProcessExit;

    public void Start(Func<Task> sessionCompletion)
    {
        if (_stopping || _worker != null)
            return;

        _worker = Task.Run(() => WatchAsync(sessionCompletion));
    }

    private async Task WatchAsync(Func<Task> sessionCompletion)
    {
        try
        {
            foreach (IProcessAttachStrategy strategy in _strategies)
                strategy.SetStatus(ProcessStatus.Waiting);

            while (await _timer.WaitForNextTickAsync() && !_stopping)
            {
                if (CurrentProcess is { } current)
                {
                    bool exited;
                    try
                    {
                        exited = current.HasExited;
                    }
                    catch (Exception error) when (IsQueryFailure(error) || error is UnauthorizedAccessException)
                    {
                        _logger.Error($"Could not check {current.Name} for exit: {error.Message}");
                        continue;
                    }

                    // A failed query is not an exit. Keep session teardown outside
                    // the recovery boundary so a drain failure reaches DisposeAsync.
                    if (_stopping)
                        break;
                    if (exited)
                    {
                        CurrentProcess = null;
                        // Consumers borrow the process until their last scan completes.
                        using (current)
                            await sessionCompletion();
                        continue;
                    }

                    foreach (IProcessAttachStrategy strategy in _strategies)
                        if (strategy.Status != ProcessStatus.Hooked && strategy.Status != ProcessStatus.Paused)
                            strategy.SetStatus(ProcessStatus.Paused);

                    await _logger.CatchAndLogAsync(current.UpdateAsync);
                    continue;
                }

                // Only one strategy can own the process handle and address map.
                foreach (IProcessAttachStrategy strategy in _strategies)
                {
                    if (_stopping || CurrentProcess != null)
                        break;
                    if (!_failedProcesses.Contains(strategy.Name))
                        TryAttach(strategy);
                }
            }
        }
        finally
        {
            if (CurrentProcess is { } current)
            {
                CurrentProcess = null;
                using (current)
                    await sessionCompletion();
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _stopping = true;
        _timer.Dispose();
        return new ValueTask(_worker ?? Task.CompletedTask);
    }

    private static bool IsQueryFailure(Exception error) =>
        error is Win32Exception or InvalidOperationException or IOException or NotSupportedException;

    private void TryAttach(IProcessAttachStrategy strategy)
    {
        strategy.SetStatus(ProcessStatus.Waiting);
        IWatchedProcess? process;
        try
        {
            process = Discover(strategy);
        }
        catch (Exception error) when (error is UnauthorizedAccessException
            or Win32Exception { NativeErrorCode: ErrorAccessDenied })
        {
            _logger.Error("Failed to open game process. Run HunterPie as Administrator!");
            _failedProcesses.Add(strategy.Name);
            return;
        }
        catch (UnsupportedGamePatchException err)
        {
            _logger.Error($"Current version ({err.Version}) of {err.Game} is not supported.\n" +
                $"This usually happens due to a new patch of the game that hasn't been mapped yet, please wait for a compatible release.");
            _failedProcesses.Add(strategy.Name);
            return;
        }
        catch (Exception error) when (IsQueryFailure(error))
        {
            _logger.Error($"Could not query {strategy.Name}: {error.Message}");
            return;
        }
        catch (Exception error)
        {
            _logger.Error($"Error details: {error}");
            _failedProcesses.Add(strategy.Name);
            return;
        }

        if (process == null)
            return;
        if (_stopping)
        {
            process.Dispose();
            return;
        }

        strategy.SetStatus(ProcessStatus.Hooked);
        CurrentProcess = process;
    }

    private WindowsGameProcess? FindAndAttach(IProcessAttachStrategy strategy)
    {
        SystemProcess[] candidates = SystemProcess.GetProcessesByName(strategy.Name);
        WindowsGameProcess? attached = null;
        try
        {
            if (_stopping)
                return null;
            SystemProcess? process = candidates.FirstOrDefault(it => !string.IsNullOrEmpty(it.MainWindowTitle));
            if (process != null && strategy.CanAttach(process) && !_stopping)
                attached = AttachToGame(strategy, process);
            return attached;
        }
        finally
        {
            foreach (SystemProcess candidate in candidates)
                if (candidate != attached?.SystemProcess)
                    candidate.Dispose();
        }
    }

    private static WindowsGameProcess AttachToGame(
        IProcessAttachStrategy strategy,
        SystemProcess process)
    {
        if (process.MainModule is null)
            throw new InvalidOperationException("Process main module is null");

        IntPtr handle = Kernel32.OpenProcess(
            dwDesiredAccess: Kernel32.PROCESS_ALL_ACCESS,
            bInheritHandle: false,
            dwProcessId: process.Id
        );

        if (handle == IntPtr.Zero)
            throw new UnauthorizedAccessException("Failed to attach to process, missing permissions");

        try
        {
            AddressMap.Add("BASE", process.MainModule.BaseAddress);

            return new WindowsGameProcess
            {
                SystemProcess = process,
                Handle = handle,
                Name = strategy.Name,
                Type = strategy.Game,
                Memory = new WindowsMemory(handle)
            };
        }
        catch
        {
            Kernel32.CloseHandle(handle);
            throw;
        }
    }
}
