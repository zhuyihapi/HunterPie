using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Observability.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

/// <summary>Opt-in, process-local diagnostics. No render loop or network activity.</summary>
public sealed class PerformanceLog : Bindable
{
    private const string Idle = "Performance log";
    private static int _sequence;
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly TimeProvider _clock;
    private readonly Func<string, TextWriter> _open;
    private readonly Action<string> _report;
    private readonly object _reportGate = new();
    private Task? _reporting;
    private string? _pendingReport;
    private long _suppressed;
    private volatile Session? _session;
    private volatile GameInfo _game = new("None", null);

    public static PerformanceLog Current { get; } = new();
    public static string Folder => ClientInfo.GetPathFor("PerformanceLogs");
    public string Status { get; private set => SetValue(ref field, value); } = Idle;
    public bool IsRecording { get; private set => SetValue(ref field, value); }
    public bool RestartPending { get; private set => SetValue(ref field, value); }
    public bool HasError { get; private set => SetValue(ref field, value); }

    public string Elapsed { get; private set => SetValue(ref field, value); } = "00:00:00";
    public string ProfileAction { get; private set => SetValue(ref field, value); } = "Profile allocations";
    public bool IsProfiling { get; private set => SetValue(ref field, value); }
    public string ProfileError { get; private set => SetValue(ref field, value); } = "";

    public void Profile(bool enable)
    {
        _dispatcher.VerifyAccess();
        if (!IsRecording || _session is not { } session)
            return;

        if (enable)
        {
            ProfileError = "";
            if (!session.Capture.StartOrRenew())
                ProfileError = "Allocation writers are busy. Try again after earlier files finish saving.";
        }
        else
            session.Capture.End("disable");
        session.UpdateDisplay();
    }

    private void ProfileFailure(string name, string message)
    {
        QueueReport(message);
        if (!_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvoke(() =>
            {
                if (_session?.Name == name || _session == null)
                {
                    ProfileError = message;
                    _session?.UpdateDisplay();
                }
            });
    }

    // Completion includes closing every file owned by this recording. UI
    // notifications are deliberately outside it so OnExit can wait without pumping.
    public Task Completion { get; private set; } = Task.CompletedTask;

    internal PerformanceLog(TimeProvider? clock = null, Func<string, TextWriter>? open = null, Action<string>? report = null)
    {
        _clock = clock ?? TimeProvider.System;
        _open = open ?? (path => new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)));
        _report = report ?? LoggerFactory.Create().Error;
    }

    private readonly record struct GameSnapshot(string Name, int Monsters, int PartySize);

    private sealed record GameInfo(string Name, IGame? Instance)
    {
        public GameSnapshot Capture()
        {
            try
            {
                return new(Name, Instance?.Monsters.Count ?? -1, Instance?.Player.Party.Size ?? -1);
            }
            catch (ObjectDisposedException)
            {
                return new(Name, -1, -1);
            }
        }
    }

    public void SetGame(GameProcessType? game, IGame? instance = null) =>
        _game = new(game?.ToString() ?? "None", instance);

    public void RecordFrame(TimeSpan time) => _session?.Counters.RecordFrame(time);

    public void RecordScan(TimeSpan elapsed) => _session?.Scan(elapsed.TotalMilliseconds);
    public void RecordSettings(TimeSpan elapsed, bool cached) => _session?.Settings(elapsed.TotalMilliseconds, cached);

    // Only the dispatcher changes ownership. While draining, keep the session
    // until its worker closes the files, and allow a queued restart to be cancelled.
    public void Toggle()
    {
        _dispatcher.VerifyAccess();
        if (IsRecording || RestartPending)
            _ = Stop();
        else if (_session is null)
            Start();
        else
        {
            RestartPending = true;
            Status = "Waiting for the previous recording to finish. Click to cancel restart.";
        }
    }

    private void Start(bool restart = false)
    {
        HasError = false;
        if (!restart)
            ProfileError = "";
        Elapsed = "00:00:00";
        string name = $"HunterPie-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}-{Interlocked.Increment(ref _sequence)}.csv";
        Session session;
        try
        {
            session = new Session(this, name);
            _session = session;
            session.Attach();
            Completion = Task.Run(session.WriteAsync);
        }
        catch (Exception ex)
        {
            _session?.Detach();
            _session = null;
            Completion = Task.FromException(ex);
            _ = Completion.Exception;
            ReportFailure(name, ex.Message);
            return;
        }

        _ = Completion.ContinueWith(task =>
        {
            // Observe faults even when shutdown discards the dispatcher callback.
            Exception? error = task.Exception?.GetBaseException();
            if (!_dispatcher.HasShutdownStarted)
                _dispatcher.BeginInvoke(() => Finish(session, error));
        }, TaskScheduler.Default);
        Status = name;
        IsRecording = true;
    }

    public Task Stop()
    {
        _dispatcher.VerifyAccess();
        RestartPending = false;
        if (_session is { } session)
        {
            session.Detach();
            IsRecording = false;
            if (!HasError)
                Status = $"Finishing {session.Name}";
        }
        return Completion;
    }

    // Only for WPF shutdown. WaitAny also returns for a faulted writer, so the
    // same Finish path can report it before the application logger is unloaded.
    internal void StopForExit(TimeSpan? timeout = null)
    {
        Task writer = Stop();
        if (_session is { } session)
        {
            if (Task.WaitAny([writer], timeout ?? TimeSpan.FromSeconds(3)) < 0)
                ReportFailure(session.Name, "Timed out waiting for the recorder to close.");
            else
                Finish(session, writer.Exception?.GetBaseException());
        }

        // The ordinary log may be on the same stalled drive.
        Task? reporting;
        lock (_reportGate)
            reporting = _reporting;
        if (reporting is { IsCompleted: false })
            _ = Task.WaitAny([reporting], TimeSpan.FromMilliseconds(100));
    }

    private void Finish(Session session, Exception? error)
    {
        if (_session != session)
            return;

        session.Detach();
        // Exit may discard the queued display update. Completion includes all allocation writers.
        if (session.Capture.LastError is { } warning)
            ProfileError = warning;
        _session = null;
        IsRecording = false;
        if (error != null)
        {
            RestartPending = false;
            ReportFailure(session.Name, error.Message);
            return;
        }
        if (!HasError)
            Status = Idle;

        if (RestartPending)
        {
            RestartPending = false;
            Start(restart: true);
        }
    }

    private void ReportFailure(string name, string reason)
    {
        if (HasError)
            return;

        HasError = true;
        string message = $"Debug recording {name} may be incomplete. {reason}";
        Status = message;
        QueueReport(message);
    }

    private void QueueReport(string message)
    {
        lock (_reportGate)
        {
            if (_reporting == null)
                _reporting = Task.Run(() => DrainReports(message));
            else
            {
                // Keep one pending filename even if the ordinary logger stalls indefinitely.
                if (_pendingReport != null)
                    _suppressed++;
                _pendingReport = message;
            }
        }
    }

    private void DrainReports(string message)
    {
        while (true)
        {
            // Never call the ordinary logger while holding the queue lock.
            try
            {
                _report(message);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"{message} ({ex.Message})");
            }

            lock (_reportGate)
            {
                if (_pendingReport == null)
                {
                    _reporting = null;
                    return;
                }

                message = _suppressed == 0 ? _pendingReport : $"{_pendingReport} ({_suppressed} suppressed)";
                _pendingReport = null;
                _suppressed = 0;
            }
        }
    }

    private sealed class Session(PerformanceLog owner, string name)
    {
        public string Name { get; } = name;
        private readonly DispatcherTimer _heartbeat = new(DispatcherPriority.Background);
        public AllocationCapture Capture { get; } = new(owner._clock, () => owner._game.Name,
            Path.Combine(Folder, name), owner._open, reason => owner.ProfileFailure(name, reason));
        private long _displaySecond = -1;
        private readonly object _gate = new();
        private readonly int _tier = RenderCapability.Tier >> 16;
        private readonly string _mode = RenderOptions.ProcessRenderMode.ToString();
        private readonly Sample _start = Sample.Read(owner._clock);
        private long _lastBeat = Stopwatch.GetTimestamp();
        private (GameSnapshot Game, Sample End)? _stopped;
        private double _lag, _scanTotal, _scanMax, _settingsMax;
        private int _scans, _hits, _misses;

        public PerformanceCounters Counters { get; } = new();
        private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(1), owner._clock);

        // Freeze cumulative metrics at the actual boundary. A slow previous
        // write must not extend a recording through the wait for disk.
        private readonly record struct Sample(long Timestamp, DateTime Utc, TimeSpan Cpu, long Allocated, TimeSpan Paused)
        {
            public static Sample Read(TimeProvider clock) => new(clock.GetTimestamp(), clock.GetUtcNow().UtcDateTime,
                Environment.CpuUsage.TotalTime, GC.GetTotalAllocatedBytes(), GC.GetTotalPauseDuration());
        }

        public void Attach()
        {
            Scannable.Measured += Counters.RecordMethod;
            _heartbeat.Interval = TimeSpan.FromMilliseconds(100);
            _heartbeat.Tick += Beat;
            _heartbeat.Start();
        }

        public void Detach()
        {
            if (_stopped != null)
                return;

            _heartbeat.Stop();
            _heartbeat.Tick -= Beat;
            Scannable.Measured -= Counters.RecordMethod;
            Counters.Stop();
            _ = Capture.Close();
            UpdateDisplay();
            lock (_gate)
            {
                _stopped = (owner._game.Capture(), Sample.Read(owner._clock));
                _lag = Math.Max(_lag, Delay());
            }

            // Wake a waiting writer, or make its next wait return false if it
            // is already writing. Only the worker drains the final interval.
            _timer.Dispose();
        }

        public void UpdateDisplay()
        {
            TimeSpan elapsed = owner._clock.GetElapsedTime(_start.Timestamp);
            _displaySecond = (long)elapsed.TotalSeconds;
            owner.Elapsed = $"{(long)elapsed.TotalHours:D2}:{elapsed:mm\\:ss}";
            TimeSpan left = Capture.Remaining;
            owner.IsProfiling = left > TimeSpan.Zero;
            owner.ProfileAction = owner.IsProfiling
                ? $"Renew ({TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds)):mm\\:ss} left)"
                : "Profile allocations";
        }

        private void Beat(object? sender, EventArgs e)
        {
            if ((long)owner._clock.GetElapsedTime(_start.Timestamp).TotalSeconds != _displaySecond)
                UpdateDisplay();
            lock (_gate)
            {
                _lag = Math.Max(_lag, Delay());
                _lastBeat = Stopwatch.GetTimestamp();
            }
        }

        private double Delay() => Stopwatch.GetElapsedTime(_lastBeat).TotalMilliseconds - 100;

        public void Scan(double ms)
        {
            lock (_gate)
            {
                if (_stopped != null)
                    return;
                _scans++;
                _scanTotal += ms;
                _scanMax = Math.Max(_scanMax, ms);
            }
        }

        public void Settings(double ms, bool cached)
        {
            lock (_gate)
            {
                if (_stopped != null)
                    return;
                if (cached)
                    _hits++;
                else
                    _misses++;
                _settingsMax = Math.Max(_settingsMax, ms);
            }
        }

        private (string Summary, GameSnapshot Game, Sample End, bool Final) TakeCounters()
        {
            lock (_gate)
            {
                (GameSnapshot game, Sample end) = _stopped ?? (owner._game.Capture(), Sample.Read(owner._clock));
                double lag = _stopped == null ? Math.Max(_lag, Delay()) : _lag;
                string result = FormattableString.Invariant($"{lag:F2},{_scans},{_scanTotal / Math.Max(1, _scans):F3},{_scanMax:F3},{_hits},{_misses},{_settingsMax:F3}");
                _scans = _hits = _misses = 0;
                _lag = _scanTotal = _scanMax = _settingsMax = 0;
                return (result, game, end, _stopped != null);
            }
        }

        public async Task WriteAsync()
        {
            try
            {
                await WriteSummaryAsync().ConfigureAwait(false);
            }
            finally
            {
                await Capture.Close().ConfigureAwait(false);
            }
        }

        private async Task WriteSummaryAsync()
        {
            string path = Path.Combine(Folder, Name);
            Directory.CreateDirectory(Folder);
            using var process = Process.GetCurrentProcess();
            using var writer = owner._open(path);
            using var details = owner._open(Path.ChangeExtension(path, "scans.csv"));
            using var methods = new StringWriter();
            details.WriteLine(PerformanceCounters.MethodColumns);
            writer.WriteLine("utc,game,render_mode,wpf_tier,interval_ms,cpu_pct,working_set_mib,private_mib,allocated_mib,gc_pause_ms,ui_delay_max_ms,scan_count,scan_avg_ms,scan_max_ms,settings_hits,settings_misses,settings_max_ms,monster_count,party_size," + PerformanceCounters.Columns);
            writer.Flush();
            Sample start = _start;
            while (true)
            {
                _ = await _timer.WaitForNextTickAsync().ConfigureAwait(false);
                // Dispose can resume the timer awaiter inline on the caller.
                // In particular, never let Stop run disk I/O on the dispatcher.
                if (owner._dispatcher.CheckAccess())
                    await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

                process.Refresh();
                var (summary, game, end, final) = TakeCounters();
                double ms = owner._clock.GetElapsedTime(start.Timestamp, end.Timestamp).TotalMilliseconds;
                double percent = 100 * (end.Cpu - start.Cpu).TotalMilliseconds / Math.Max(1, ms) / Environment.ProcessorCount;
                const double mib = 1024 * 1024;
                string timestamp = end.Utc.ToString("O");
                // Snapshot every stream before doing I/O. Measurements arriving
                // during a slow write belong to the next (possibly final) row.
                string extra = Counters.Take(timestamp, game.Name, methods);
                Capture.Collect();
                string row = FormattableString.Invariant($"{timestamp},{game.Name},{_mode},{_tier},{ms:F1},{percent:F2},{process.WorkingSet64 / mib:F2},{process.PrivateMemorySize64 / mib:F2},{(end.Allocated - start.Allocated) / mib:F2},{(end.Paused - start.Paused).TotalMilliseconds:F2},{summary},{game.Monsters},{game.PartySize},{extra}");
                details.Write(methods.GetStringBuilder());
                details.Flush();
                methods.GetStringBuilder().Clear();
                writer.WriteLine(row);
                writer.Flush();
                if (final)
                    return;
                start = end;
            }
        }
    }
}
