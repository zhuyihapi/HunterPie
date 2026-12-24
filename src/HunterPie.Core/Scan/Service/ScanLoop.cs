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

internal class ScanLoop(Action<TimeSpan> record, Func<double>? pollingMilliseconds = null) : IScanService, IDisposable
{
    private static readonly Meter Metrics = new("HunterPie.Scan");
    private static readonly Histogram<double> Intervals = Metrics.CreateHistogram<double>("scan.interval", "ms");
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly object _gate = new();
    private ScanPass _pass = new();
    // Set once on the dedicated worker. Continuations that captured the root
    // service must still register against the originating attachment.
    private readonly AsyncLocal<ScanPass?> _executing = new();
    private Task _worker = Task.CompletedTask;
    private CancellationTokenRegistration _registration;
    private CancellationTokenSource? _active;

    public Observable<long> ElapsedTime => Registration.ElapsedTime;

    internal ScanPass Registration
    {
        get
        {
            if (_executing.Value is { } pass)
                return pass;
            lock (_gate)
                return _pass;
        }
    }

    public void Start(CancellationToken cancellationToken) =>
        Start(cancellationToken, Environment.GetEnvironmentVariable("HUNTERPIE_SCAN_EXPERIMENT") == "1");

    internal void Start(CancellationToken cancellationToken, bool fixedRate)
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
            _worker = Task.Factory.StartNew(async () =>
            {
                try
                {
                    _executing.Value = pass;
                    ExecuteScanPolling(pass, source.Token, fixedRate);
                }
                finally
                {
                    Stop(source);
                    source.Dispose();
                    await pass.Pending.ConfigureAwait(false);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        }
    }

    private void ExecuteScanPolling(ScanPass pass, CancellationToken token, bool fixedRate)
    {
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
                pass.ElapsedTime.Value = (long)elapsed.TotalMicroseconds;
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

            var period = TimeSpan.FromMilliseconds(pollingMilliseconds?.Invoke() ?? ClientConfig.Config.Client.PollingRate.Current);
            var delay = ScanPass.Delay(period, Stopwatch.GetElapsedTime(start), fixedRate);
            if (token.WaitHandle.WaitOne((int)Math.Ceiling(delay.TotalMilliseconds)))
                return;
        }
    }

    public void Add(Scannable scannable) => Registration.Add(scannable);
    public void Remove(Scannable scannable) => Registration.Remove(scannable);

    private void Stop(CancellationTokenSource source)
    {
        lock (_gate)
        {
            if (_active != source)
                return;
            _active = null;
            _pass.Retire();
            _pass = new(_pass.ElapsedTime);
            source.Cancel();
        }
    }

    public Task DrainAsync()
    {
        lock (_gate)
        {
            // A failed constructor can register scanners before Start.
            _registration.Unregister();
            if (_active != null)
                Stop(_active);
            else
            {
                _pass.Retire();
                _pass = new(_pass.ElapsedTime);
            }
            return _worker;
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
