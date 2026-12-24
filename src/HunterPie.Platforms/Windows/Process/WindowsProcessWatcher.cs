using HunterPie.Core.Address.Map;
using HunterPie.Core.Domain.Interfaces;
using HunterPie.Core.Domain.Process;
using HunterPie.Core.Domain.Process.Events;
using HunterPie.Core.Domain.Process.Exceptions;
using HunterPie.Core.Domain.Process.Internal;
using HunterPie.Core.Domain.Process.Service;
using HunterPie.Core.Extensions;
using HunterPie.Core.Utils;
using HunterPie.Core.Observability.Logging;
using HunterPie.Platforms.Windows.Api.Kernel;
using HunterPie.Platforms.Windows.Memory;
using SystemProcess = System.Diagnostics.Process;

namespace HunterPie.Platforms.Windows.Process;

internal class WindowsProcessWatcher(IProcessAttachStrategy[] strategies) : IControllableWatcherService, IEventDispatcher
{
    private readonly ILogger _logger = LoggerFactory.Create();

    private readonly PeriodicTimer _timer = new(TimeSpan.FromMilliseconds(150));
    private Task? _worker;
    private volatile bool _stopping;
    private readonly IProcessAttachStrategy[] _strategies = strategies;
    private readonly HashSet<string> _failedProcesses = new();

    public WindowsGameProcess? CurrentProcess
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
            else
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

            while (await _timer.WaitForNextTickAsync())
            {
                if (CurrentProcess is { } current)
                {
                    if (current.SystemProcess.HasExited)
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
                        FindAndAttach(strategy);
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

    private void FindAndAttach(IProcessAttachStrategy strategy)
    {
        strategy.SetStatus(ProcessStatus.Waiting);

        SystemProcess[] candidates = SystemProcess.GetProcessesByName(strategy.Name);
        try
        {
            SystemProcess? process = candidates.FirstOrDefault(it => !string.IsNullOrEmpty(it.MainWindowTitle));
            if (process == null || !strategy.CanAttach(process) || _stopping)
                return;

            CurrentProcess = AttachToGame(strategy, process);
            return;
        }
        catch (UnauthorizedAccessException)
        {
            _logger.Error("Failed to open game process. Run HunterPie as Administrator!");
        }
        catch (UnsupportedGamePatchException err)
        {
            _logger.Error($"Current version ({err.Version}) of {err.Game} is not supported.\n" +
                $"This usually happens due to a new patch of the game that hasn't been mapped yet, please wait patiently until the developer has time to look into it.");
        }
        catch (Exception err)
        {
            _logger.Error($"Error details: {err}");
        }

        finally
        {
            foreach (SystemProcess candidate in candidates)
                if (candidate != CurrentProcess?.SystemProcess)
                    candidate.Dispose();
        }

        _failedProcesses.Add(strategy.Name);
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
            strategy.SetStatus(ProcessStatus.Hooked);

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
