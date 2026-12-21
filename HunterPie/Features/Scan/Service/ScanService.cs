using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Observability.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Features.Scan.Service;

internal class ScanService : IControllableScanService, IDisposable
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private Task? _task;
    private readonly HashSet<Scannable> _scannables = new();
    private readonly object _gate = new();
    private Scannable[]? _snapshot;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public Observable<long> ElapsedTime { get; } = 0;

    public void Start(CancellationToken cancellationToken)
    {
        _task = Task.Factory.StartNew(
            action: () => ExecuteScanPolling(cancellationToken),
            cancellationToken: cancellationToken,
            creationOptions: TaskCreationOptions.LongRunning,
            scheduler: TaskScheduler.Default
        );
    }

    private void ExecuteScanPolling(CancellationToken cancellationToken)
    {
        while (true)
            try
            {
                _stopwatch.Restart();
                Scan(cancellationToken);
                _stopwatch.Stop();
                ElapsedTime.Value = (long)_stopwatch.Elapsed.TotalMicroseconds;
                HunterPie.UI.Diagnostics.PerformanceLog.Current.RecordScan(_stopwatch.Elapsed);

                Thread.Sleep(
                    timeout: TimeSpan.FromMilliseconds(
                        value: ClientConfig.Config.Client.PollingRate.Current
                    )
                );
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    _scannables.Clear();
                    _snapshot = null;
                }
                _logger.Debug("clearing all scannable functions");
                return;
            }
            catch (Exception ex)
            {
                _logger.Error(ex.ToString());
            }
    }

    private void Scan(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Scannable[] snapshot;
        lock (_gate)
            snapshot = _snapshot ??= _scannables.ToArray();

        // A callback may add or remove another scanner. Keep this pass stable and
        // avoid allocating a task array if every callback completes synchronously.
        Task[]? tasks = null;
        for (int i = 0; i < snapshot.Length; i++)
        {
            Task task = snapshot[i].ScanAsync();
            if (tasks == null)
            {
                if (task.IsCompletedSuccessfully)
                    continue;

                tasks = new Task[snapshot.Length];
                Array.Fill(tasks, Task.CompletedTask, 0, i);
            }
            tasks[i] = task;
        }

        if (tasks != null)
            Task.WaitAll(tasks, cancellationToken);
        else
            cancellationToken.ThrowIfCancellationRequested();
    }

    public void Add(Scannable scannable)
    {
        lock (_gate)
            if (_scannables.Add(scannable))
                _snapshot = null;
    }

    public void Remove(Scannable scannable)
    {
        lock (_gate)
            if (_scannables.Remove(scannable))
                _snapshot = null;
    }

    public void Dispose()
    {
        _task?.Dispose();
    }
}
