using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Observability.Logging;
using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Scan.Service;

internal class ScanLoop(Action<TimeSpan> record) : IScanService, IDisposable
{
    private static readonly Meter Metrics = new("HunterPie.Scan");
    private static readonly Histogram<double> Intervals = Metrics.CreateHistogram<double>("scan.interval", "ms");
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly object _gate = new();
    private ScanPass _pass = new();
    private CancellationTokenRegistration _registration;
    private CancellationTokenSource? _active;

    public Observable<long> ElapsedTime { get; } = 0;

    public void Start(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_active != null)
                throw new InvalidOperationException("Scanning already active.");

            _registration.Unregister();
            var source = new CancellationTokenSource();
            _active = source;
            var pass = _pass;
            // Retire before the next attachment can register its scanners.
            _registration = cancellationToken.Register(() => Stop(source));
            _ = Task.Factory.StartNew(() =>
            {
                try
                {
                    ExecuteScanPolling(pass, source.Token);
                }
                finally
                {
                    Stop(source);
                    source.Dispose();
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    private void ExecuteScanPolling(ScanPass pass, CancellationToken token)
    {
        bool fixedRate = Environment.GetEnvironmentVariable("HUNTERPIE_SCAN_EXPERIMENT") == "1";
        long previous = 0;
        while (!token.IsCancellationRequested)
        {
            long start = Stopwatch.GetTimestamp();
            if (previous != 0 && Intervals.Enabled)
                Intervals.Record(Stopwatch.GetElapsedTime(previous, start).TotalMilliseconds);
            previous = start;
            try
            {
                pass.Run(token, fixedRate ? 8 : int.MaxValue);
                var elapsed = Stopwatch.GetElapsedTime(start);
                ElapsedTime.Value = (long)elapsed.TotalMicroseconds;
                record(elapsed);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.Error(ex.ToString());
            }

            var period = TimeSpan.FromMilliseconds(ClientConfig.Config.Client.PollingRate.Current);
            var delay = ScanPass.Delay(period, Stopwatch.GetElapsedTime(start), fixedRate);
            if (token.WaitHandle.WaitOne((int)Math.Ceiling(delay.TotalMilliseconds)))
                return;
        }
    }

    public void Add(Scannable scannable)
    {
        lock (_gate)
            _pass.Add(scannable);
    }

    public void Remove(Scannable scannable)
    {
        lock (_gate)
            _pass.Remove(scannable);
    }

    private void Stop(CancellationTokenSource source)
    {
        lock (_gate)
        {
            if (_active != source)
                return;
            _active = null;
            _pass = new();
            source.Cancel();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _registration.Unregister();
            if (_active != null)
                Stop(_active);
        }
    }
}
