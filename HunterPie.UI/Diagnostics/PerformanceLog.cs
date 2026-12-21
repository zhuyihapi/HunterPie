using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game.Entity.Game;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

/// <summary>Opt-in, process-local diagnostics. No render loop or network activity.</summary>
public sealed class PerformanceLog : Bindable
{
    public static PerformanceLog Current { get; } = new();
    public static string Folder => ClientInfo.GetPathFor("PerformanceLogs");
    public string Status { get; private set => SetValue(ref field, value); } = "Performance log";
    public bool IsRecording { get; private set => SetValue(ref field, value); }
    private sealed record GameInfo(string Name, IGame? Instance);
    private volatile GameInfo _game = new("None", null);
    public void SetGame(GameProcessType? game, IGame? instance = null) =>
        _game = new(game?.ToString() ?? "None", instance);

    public void RecordFrame(TimeSpan time) => _session?.Counters.RecordFrame(time);

    private volatile Session? _session;
    private PerformanceLog() { }

    public void RecordScan(TimeSpan elapsed) => _session?.Scan(elapsed.TotalMilliseconds);
    public void RecordSettings(TimeSpan elapsed, bool cached) => _session?.Settings(elapsed.TotalMilliseconds, cached);

    // Start and stop on the main dispatcher. The worker owns the stream and flushes on stop.
    public void Toggle()
    {
        if (IsRecording)
            Stop();
        else
            Start();
    }

    private async void Start()
    {
        string name = $"HunterPie-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.csv";
        var session = new Session();
        _session = session;
        IsRecording = true;
        Status = name;
        try
        {
            await Task.Run(() => session.WriteAsync(Path.Combine(Folder, name)));
        }
        catch (Exception ex)
        {
            if (_session == session)
            {
                Status = ex.Message;
                System.Windows.MessageBox.Show(ex.Message, "Performance log");
            }
        }
        finally
        {
            session.Dispose();
            if (_session == session)
            {
                _session = null;
                IsRecording = false;
            }
        }
    }

    public void Stop()
    {
        _session?.Cancel();
        _session = null;
        IsRecording = false;
        Status = "Performance log";
    }

    private sealed class Session : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly DispatcherTimer _heartbeat = new(DispatcherPriority.Background);
        private readonly object _gate = new();
        private readonly int _tier = RenderCapability.Tier >> 16;
        private readonly string _mode = RenderOptions.ProcessRenderMode.ToString();
        private long _lastBeat = Stopwatch.GetTimestamp();
        private double _lag, _scanTotal, _scanMax, _settingsMax;
        private int _scans, _hits, _misses;

        public PerformanceCounters Counters { get; } = new();

        public Session()
        {
            Scannable.Measured += Counters.RecordMethod;
            _heartbeat.Interval = TimeSpan.FromMilliseconds(100);
            _heartbeat.Tick += (_, _) =>
            {
                lock (_gate)
                {
                    _lag = Math.Max(_lag, Delay());
                    _lastBeat = Stopwatch.GetTimestamp();
                }
            };
            _heartbeat.Start();
        }

        private double Delay() => Stopwatch.GetElapsedTime(_lastBeat).TotalMilliseconds - 100;

        public void Scan(double ms)
        {
            lock (_gate)
            {
                _scans++;
                _scanTotal += ms;
                _scanMax = Math.Max(_scanMax, ms);
            }
        }

        public void Settings(double ms, bool cached)
        {
            lock (_gate)
            {
                if (cached)
                    _hits++;
                else
                    _misses++;
                _settingsMax = Math.Max(_settingsMax, ms);
            }
        }

        private string TakeCounters()
        {
            lock (_gate)
            {
                string result = FormattableString.Invariant($"{Math.Max(_lag, Delay()):F2},{_scans},{_scanTotal / Math.Max(1, _scans):F3},{_scanMax:F3},{_hits},{_misses},{_settingsMax:F3}");
                _scans = _hits = _misses = 0;
                _lag = _scanTotal = _scanMax = _settingsMax = 0;
                return result;
            }
        }

        public async Task WriteAsync(string path)
        {
            Directory.CreateDirectory(Folder);
            using var process = Process.GetCurrentProcess();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            using var details = new StreamWriter(new FileStream(Path.ChangeExtension(path, "scans.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            using var allocations = new StreamWriter(new FileStream(Path.ChangeExtension(path, "allocations.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            using var sampler = new AllocationSampler();
            allocations.WriteLine("utc,game,type,samples");
            using var buffer = new StringWriter();
            details.WriteLine(PerformanceCounters.MethodColumns);
            writer.AutoFlush = true;
            writer.WriteLine("utc,game,render_mode,wpf_tier,interval_ms,cpu_pct,working_set_mib,private_mib,allocated_mib,gc_pause_ms,ui_delay_max_ms,scan_count,scan_avg_ms,scan_max_ms,settings_hits,settings_misses,settings_max_ms,monster_count,party_size," + PerformanceCounters.Columns);
            long start = Stopwatch.GetTimestamp();
            TimeSpan cpu = process.TotalProcessorTime;
            long allocated = GC.GetTotalAllocatedBytes();
            TimeSpan paused = GC.GetTotalPauseDuration();

            while (true)
            {
                try
                {
                    await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }

                process.Refresh();
                long now = Stopwatch.GetTimestamp();
                double ms = Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
                TimeSpan nextCpu = process.TotalProcessorTime;
                long nextAllocated = GC.GetTotalAllocatedBytes();
                TimeSpan nextPaused = GC.GetTotalPauseDuration();
                double percent = 100 * (nextCpu - cpu).TotalMilliseconds / Math.Max(1, ms) / Environment.ProcessorCount;
                const double mib = 1024 * 1024;
                string timestamp = DateTime.UtcNow.ToString("O");
                var game = Current._game;
                string extra = Counters.Take(timestamp, game.Name, buffer);
                details.Write(buffer.GetStringBuilder());
                details.Flush();
                buffer.GetStringBuilder().Clear();
                sampler.Take(timestamp, game.Name, buffer);
                allocations.Write(buffer.GetStringBuilder());
                allocations.Flush();
                buffer.GetStringBuilder().Clear();
                writer.WriteLine(FormattableString.Invariant($"{timestamp},{game.Name},{_mode},{_tier},{ms:F1},{percent:F2},{process.WorkingSet64 / mib:F2},{process.PrivateMemorySize64 / mib:F2},{(nextAllocated - allocated) / mib:F2},{(nextPaused - paused).TotalMilliseconds:F2},{TakeCounters()},{game.Instance?.Monsters.Count ?? -1},{game.Instance?.Player.Party.Size ?? -1},{extra}"));
                if (_stop.IsCancellationRequested)
                    return;
                (start, cpu, allocated, paused) = (now, nextCpu, nextAllocated, nextPaused);
            }
        }

        public void Cancel()
        {
            Scannable.Measured -= Counters.RecordMethod;
            _heartbeat.Stop();
            _stop.Cancel();
        }

        public void Dispose()
        {
            Scannable.Measured -= Counters.RecordMethod;
            _heartbeat.Stop();
            _stop.Dispose();
        }
    }
}
