using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Observability.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Overlay.Views;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

/// <summary>Opt-in, process-local diagnostics. No render loop or network activity.</summary>
public sealed class PerformanceLog : Bindable
{
    private const string Idle = "Performance log";
    private readonly RecordingLimits _limits;
    internal string OutputFolder { get; }
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly TimeProvider _clock;
    private readonly Func<string, TextWriter> _open;
    private readonly Action<string> _report;
    private readonly Action<string> _historySink;
    private readonly object _historyGate = new();
    private bool _sendingHistory;
    private string[]? _pendingHistory;
    private readonly object _reportGate = new();
    private Task? _reporting;
    private string? _pendingReport;
    private long _suppressed;
    private volatile Session? _session;
    private volatile GameInfo _game = new("None", null);

    public static PerformanceLog Current { get; } = new()
    {
        ProfileOnStart = ClientConfig.Config.Client.ProfileAllocationsOnDebugStart,
        TraceOnStart = ClientConfig.Config.Client.TraceHudGaps
    };
    public Observable<bool> ProfileOnStart { get; internal init; } = false;
    public Observable<bool> TraceOnStart { get; internal init; } = false;
    private static bool TraceForced => Environment.GetEnvironmentVariable("HUNTERPIE_GAP_TRACE") == "1";
    public bool TraceOverride { get; private set => SetValue(ref field, value); } = TraceForced;
    public bool IsTracing { get; private set => SetValue(ref field, value); }
    public static string Folder => ClientInfo.GetPathFor("PerformanceLogs");
    public string Status { get; private set => SetValue(ref field, value); } = Idle;
    public bool IsRecording { get; private set => SetValue(ref field, value); }
    public bool RestartPending { get; private set => SetValue(ref field, value); }
    public bool HasError { get; private set => SetValue(ref field, value); }

    public string Elapsed { get; private set => SetValue(ref field, value); } = "00:00:00";
    public string ProfileAction { get; private set => SetValue(ref field, value); } = "Profile allocations";
    public bool IsProfiling { get; private set => SetValue(ref field, value); }
    public string ProfileError { get; private set => SetValue(ref field, value); } = "";

    public string IncidentStatus { get; private set => SetValue(ref field, value); } = "";
    public bool CanMark { get; private set => SetValue(ref field, value); }

    public void MarkIncident()
    {
        _dispatcher.VerifyAccess();
        if (!CanMark || !IsRecording || _session is not { } session)
            return;
        if (session.Mark())
        {
            CanMark = false;
            IncidentStatus = "Collecting incident. Stop saves a shorter window.";
        }
    }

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

    internal PerformanceLog(TimeProvider? clock = null, Func<string, TextWriter>? open = null, Action<string>? report = null,
        RecordingLimits? limits = null, string? folder = null, Action<string>? historySink = null)
    {
        _limits = limits ?? RecordingLimits.Default;
        OutputFolder = folder ?? Folder;
        _clock = clock ?? TimeProvider.System;
        _open = open ?? (path => new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)));
        _report = report ?? LoggerFactory.Create().Error;
        _historySink = historySink ?? LoggerFactory.Create().Info;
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

    public string CurrentGame => _game.Name;

    public event EventHandler<GameProcessType>? GameAttached;

    public void SetGame(GameProcessType? game, IGame? instance = null)
    {
        _game = new(game?.ToString() ?? "None", instance);
        if (game.HasValue) GameAttached?.Invoke(this, game.Value);
    }

    private WidgetView? _monsterWidget;
    public void SetMonsterWidget(WidgetView? view)
    {
        _monsterWidget = view;
        if (IsRecording)
            _session?.Probe?.Attach(view?.PART_Content, view?.Context);
    }

    public void RecordFrame(TimeSpan time) => _session?.Counters.RecordFrame(time);

    // The writer keeps its session until Finish, after recording sources detach.
    internal GapTrace? GapTiming => IsRecording ? _session?.Counters.Trace : null;

    public void RecordScan(TimeSpan elapsed)
    {
        var session = _session;
        session?.Counters.Trace?.Scan();
        session?.Scan(elapsed.TotalMilliseconds);
    }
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
        string id = $"HunterPie-{_clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        string name = id + ".csv";
        Session session;
        try
        {
            TraceOverride = TraceForced;
            session = new Session(this, TraceOverride || TraceOnStart.Value, name,
                new RecordingStore(OutputFolder, id, _clock, _limits, _open));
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
        IsTracing = session.Counters.Trace != null;
        IsRecording = true;
        CanMark = true;
        if (ProfileOnStart.Value)
        {
            session.Capture.StartOrRenew();
            session.UpdateDisplay();
        }
    }

    internal static string FormatEvent(WildsRow e) =>
        FormattableString.Invariant($"{e.First:O},{e.Last:O},{e.Stage},{e.Epoch},{e.Entity},{e.MonsterId},{e.Step},{e.Reason},{e.Count}");

    /// <summary>Snapshot and flush all recording streams. Requests share a barrier only until its snapshot is taken.</summary>
    public Task FlushAsync()
    {
        _dispatcher.VerifyAccess();
        return IsRecording && _session is { } session ? session.FlushAsync() : Completion;
    }

    public Task Stop()
    {
        _dispatcher.VerifyAccess();
        RestartPending = false;
        if (_session is { } session)
        {
            CanMark = false;
            session.Detach();
            IsRecording = false;
            IsTracing = false;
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
        if (session.ExportStatus is { Length: > 0 } result)
            IncidentStatus = result;
        CanMark = false;
        _session = null;
        IsRecording = false;
        IsTracing = false;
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

    // Independent of error reporting and exit. Keep only the latest waiting batch.
    private void QueueHistory(string[] batch)
    {
        if (batch.Length == 0)
            return;

        lock (_historyGate)
        {
            if (_sendingHistory)
            {
                _pendingHistory = batch;
                return;
            }
            _sendingHistory = true;
            _ = Task.Run(() => DrainHistory(batch));
        }
    }

    private void DrainHistory(string[] batch)
    {
        while (true)
        {
            try
            {
                foreach (string line in batch)
                    _historySink(line);
            }
            catch (Exception)
            {
                // Drop the failed batch. Reporting through the same sink could recurse.
            }

            lock (_historyGate)
            {
                if (_pendingHistory == null)
                {
                    _sendingHistory = false;
                    return;
                }
                batch = _pendingHistory;
                _pendingHistory = null;
            }
        }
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

    private sealed class Session(PerformanceLog owner, bool traceGaps, string name, RecordingStore store)
    {
        public string Name { get; } = name;
        private readonly DispatcherTimer _heartbeat = new(DispatcherPriority.Background);
        public AllocationCapture Capture { get; } = new(owner._clock, () => owner._game.Name,
            Path.Combine(owner.OutputFolder, name), store.Open, reason => owner.ProfileFailure(name, reason));
        private long _displaySecond = -1;
        private readonly object _gate = new();
        private readonly int _tier = RenderCapability.Tier >> 16;
        private readonly string _mode = RenderOptions.ProcessRenderMode.ToString();
        private readonly Sample _start = Sample.Read(owner._clock);
        private long _lastBeat = Stopwatch.GetTimestamp();
        private (GameSnapshot Game, Sample End)? _stopped;
        private double _lag, _scanTotal, _scanMax, _settingsMax;
        private long _scans, _hits, _misses;

        public PerformanceCounters Counters { get; } = new(traceGaps);
        private readonly WildsTrace _wilds = new(owner._clock);
        public WildsWidgetProbe? Probe { get; private set; }

        // The wake-up contains no data. A stalled writer leaves one pending
        // wake-up and one live interval, never a queue of formatted snapshots.
        private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
        private ITimer? _timer;
        private long _ticks;
        private TaskCompletionSource? _pendingFlush;
        private TaskCompletionSource? _activeFlush;
        private bool _writerFailed;

        public Task FlushAsync()
        {
            lock (_gate)
            {
                if (_writerFailed || _stopped != null)
                    return owner.Completion;
                if (_pendingFlush == null)
                {
                    _pendingFlush = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (_activeFlush == null)
                        _wake.Writer.TryWrite(true);
                }
                return _pendingFlush.Task;
            }
        }

        private Incident? _incident;
        private Task _initial = Task.CompletedTask;
        private Task<string> _export = Task.FromResult("");

        public string? ExportStatus => _export.IsCompletedSuccessfully ? _export.Result : null;

        public bool Mark()
        {
            lock (_gate)
            {
                if (_writerFailed || _stopped != null || _incident != null || !_export.IsCompleted)
                    return false;
                _incident = new(owner._clock.GetUtcNow().UtcDateTime, _start.Utc, owner._game.Name,
                    _mode, _tier, Capture.Remaining > TimeSpan.Zero);
                _initial = FlushAsync();
                return true;
            }
        }

        // The active journal protects all source segments until export completes.
        // Neither the dispatcher nor the summary writer waits for export during recording.
        private void BeginExport(DateTime end, Task barrier)
        {
            if (_incident is not { } incident)
                return;
            _incident = null;
            var ready = Task.WhenAll(_initial, barrier);
            _export = Task.Run(async () =>
            {
                string status;
                try
                {
                    try
                    {
                        await ready.ConfigureAwait(false);
                    }
                    catch (AllocationCapture.ProfileException) when (
                        ready.Exception!.InnerExceptions.All(e => e is AllocationCapture.ProfileException))
                    {
                        // Explicit flush callers still see the error. The profile writer
                        // already reported it, so only annotate affected incident windows.
                    }
                    if (_writerFailed)
                        throw new IOException("Recording data is incomplete.");
                    string result = incident.Save(owner.OutputFolder, end, store.Snapshot(), Capture.FailedWindows());
                    status = $"Incident saved locally in Logs/Exports/{result}";
                }
                catch (Exception ex)
                {
                    status = $"Incident export failed. {ex.Message}";
                    owner.QueueReport(status);
                }
                return status;
            });
            _ = _export.ContinueWith(done =>
            {
                if (!owner._dispatcher.HasShutdownStarted)
                    owner._dispatcher.BeginInvoke(() =>
                    {
                        if (owner._session == this && _export == done)
                        {
                            owner.IncidentStatus = done.Result;
                            owner.CanMark = owner.IsRecording;
                        }
                    });
            }, TaskScheduler.Default);
        }

        private void Tick(object? state)
        {
            lock (_gate)
            {
                if (_stopped != null || _writerFailed)
                    return;
                if (_incident is { } pending && owner._clock.GetUtcNow().UtcDateTime >= pending.End)
                    BeginExport(pending.End, FlushAsync());
                _ticks++;
                _wake.Writer.TryWrite(true);
            }
        }

        // Freeze cumulative metrics at the actual boundary. A slow previous
        // write must not extend a recording through the wait for disk.
        private readonly record struct Sample(long Timestamp, DateTime Utc, TimeSpan Cpu, long Allocated, TimeSpan Paused)
        {
            public static Sample Read(TimeProvider clock) => new(clock.GetTimestamp(), clock.GetUtcNow().UtcDateTime,
                Environment.CpuUsage.TotalTime, GC.GetTotalAllocatedBytes(), GC.GetTotalPauseDuration());
        }

        private HudTiming? _timing;

        public void Attach()
        {
            store.WakeOnFailure = () => _wake.Writer.TryWrite(true);
            _timer = owner._clock.CreateTimer(Tick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            if (HudTiming.Enabled)
                _timing = new();
            _wilds.Start();
            Probe = new WildsWidgetProbe(_wilds, () => (owner._game.Instance as MHWildsGame)?.TraceStage);
            Probe.Attach(owner._monsterWidget?.PART_Content, owner._monsterWidget?.Context);
            Probe.Refresh();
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
            Probe?.Attach(null, null);
            Probe = null;
            _timing?.Dispose();
            _wilds.Stop();
            Counters.Stop();
            _ = Capture.Close();
            UpdateDisplay();
            GameSnapshot current = owner._game.Capture();
            lock (_gate)
            {
                _stopped = (current, Sample.Read(owner._clock));
                _lag = Math.Max(_lag, Delay());
            }

            _timer?.Dispose();
            _wake.Writer.TryWrite(true);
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
            {
                UpdateDisplay();
                if (owner._game.Instance is MHWildsGame)
                    Probe?.Refresh();
            }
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

        private readonly record struct Interval(double Lag, long Scans, double ScanTotal, double ScanMax,
            long Hits, long Misses, double SettingsMax, long Ticks, TaskCompletionSource? Flush,
            GameSnapshot Game, Sample End, bool Final)
        {
            public string Summary => FormattableString.Invariant($"{Lag:F2},{Scans},{ScanTotal / Math.Max(1, Scans):F3},{ScanMax:F3},{Hits},{Misses},{SettingsMax:F3}");
        }

        private Interval TakeCounters()
        {
            // Reading game collections can take application locks. Keep them
            // independent of the scan and settings producers.
            GameSnapshot? stoppedGame;
            lock (_gate)
                stoppedGame = _stopped?.Game;
            GameSnapshot current = stoppedGame ?? owner._game.Capture();

            lock (_gate)
            {
                // A tick, Stop and a flush may have arrived together.
                _wake.Reader.TryRead(out _);
                (GameSnapshot game, Sample end) = _stopped ?? (current, Sample.Read(owner._clock));
                double lag = _stopped == null ? Math.Max(_lag, Delay()) : _lag;
                // A sealed snapshot cannot cover later callers. Keep a single
                // follow-up while allocation I/O drains. Stop has already closed
                // the allocation queue, so the final row can cover that request.
                TaskCompletionSource? request = null;
                if (_pendingFlush != null && (_activeFlush == null || _stopped != null))
                {
                    request = _activeFlush = _pendingFlush;
                    _pendingFlush = null;
                }
                var result = new Interval(lag, _scans, _scanTotal, _scanMax, _hits, _misses, _settingsMax,
                    _ticks, request, game, end, _stopped != null);
                _ticks = _scans = _hits = _misses = 0;
                _lag = _scanTotal = _scanMax = _settingsMax = 0;
                return result;
            }
        }

        public async Task WriteAsync()
        {
            try
            {
                await WriteSummaryAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _writerFailed = true;
                    _activeFlush?.TrySetException(ex);
                    _pendingFlush?.TrySetException(ex);
                }
                throw;
            }
            finally
            {
                await Capture.Close().ConfigureAwait(false);
                lock (_gate)
                    BeginExport(_stopped?.End.Utc ?? owner._clock.GetUtcNow().UtcDateTime, Task.CompletedTask);
                await _export.ConfigureAwait(false);
                store.Finish(!_writerFailed && Capture.LastError == null);
                store.CheckCapacity();
                var history = _wilds.Damage.Summary();
                owner.QueueHistory(_timing == null ? history : history.Concat(_timing.Summary()).ToArray());
            }
        }

        private async Task CompleteFlushAsync(TaskCompletionSource request, Task allocations)
        {
            Exception? failure = null;
            try
            {
                await allocations.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            lock (_gate)
            {
                if (failure == null)
                    request.TrySetResult();
                else
                    request.TrySetException(failure);
                if (_activeFlush == request)
                {
                    _activeFlush = null;
                    if (_pendingFlush != null)
                        _wake.Writer.TryWrite(true);
                }
            }
        }

        private async Task WriteSummaryAsync()
        {
            string path = Path.Combine(owner.OutputFolder, Name);
            using var process = Process.GetCurrentProcess();
            using var writer = store.Open(path);
            using var details = store.Open(Path.ChangeExtension(path, "scans.csv"));
            // RecordingStore creates a file only on the first header write.
            using var events = store.Open(Path.ChangeExtension(path, "events.csv"));
            bool eventHeader = false;
            writer.WriteLine("utc,game,render_mode,wpf_tier,interval_ms,cpu_pct,working_set_mib,private_mib,allocated_mib,gc_pause_ms,ui_delay_max_ms,scan_count,scan_avg_ms,scan_max_ms,settings_hits,settings_misses,settings_max_ms,monster_count,party_size," + Counters.Columns + ",coalesced_ticks");
            details.WriteLine(ScanCsv.Compact);
            writer.Flush();
            Sample start = _start;
            long lastFlush = start.Timestamp;
            Task completing = Task.CompletedTask;
            while (true)
            {
                await _wake.Reader.ReadAsync().ConfigureAwait(false);
                store.CheckCapacity();
                process.Refresh();
                Interval interval = TakeCounters();
                Sample end = interval.End;
                GameSnapshot game = interval.Game;
                bool flush = interval.Final || interval.Flush != null ||
                    owner._clock.GetElapsedTime(lastFlush, end.Timestamp) >= TimeSpan.FromSeconds(5);
                double ms = owner._clock.GetElapsedTime(start.Timestamp, end.Timestamp).TotalMilliseconds;
                double percent = 100 * (end.Cpu - start.Cpu).TotalMilliseconds / Math.Max(1, ms) / Environment.ProcessorCount;
                const double mib = 1024 * 1024;
                string timestamp = end.Utc.ToString("O");
                // Snapshot every stream before doing I/O. Measurements arriving
                // during a slow write belong to the next (possibly final) row.
                Task allocations = Capture.Collect(flush, interval.Flush != null);
                var observations = _wilds.Take(interval.Final || interval.Flush != null);
                string extra = Counters.Take(timestamp, game.Name, details);
                if (observations != null)
                {
                    if (!eventHeader)
                    {
                        events.WriteLine(EventCsv.Compact);
                        eventHeader = true;
                    }
                    foreach (var e in observations)
                        events.WriteLine(EventCsv.Format(e));
                }
                string row = FormattableString.Invariant($"{timestamp},{game.Name},{_mode},{_tier},{ms:F1},{percent:F2},{process.WorkingSet64 / mib:F2},{process.PrivateMemorySize64 / mib:F2},{(end.Allocated - start.Allocated) / mib:F2},{(end.Paused - start.Paused).TotalMilliseconds:F2},{interval.Summary},{game.Monsters},{game.PartySize},{extra},{Math.Max(0, interval.Ticks - 1)}");
                writer.WriteLine(row);
                if (flush)
                {
                    events.Flush();
                    details.Flush();
                    writer.Flush();
                    lastFlush = end.Timestamp;
                    if (interval.Flush != null)
                    {
                        if (interval.Final)
                            await completing.ConfigureAwait(false);
                        completing = CompleteFlushAsync(interval.Flush, allocations);
                    }
                }
                if (interval.Final)
                {
                    await completing.ConfigureAwait(false);
                    return;
                }
                start = end;
            }
        }
    }
}
