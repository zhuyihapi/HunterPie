using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Enums;
using HunterPie.UI.Diagnostics;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

internal static partial class Program
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);

    // Drive the recording timer without relying on a particular disk speed.
    private sealed class RecordingClock : TimeProvider, ITimer
    {
        private Action _tick;
        private long _ticks;
        public bool Running => _tick != null;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
        private Deadline _deadline;
        private sealed class Deadline(RecordingClock clock, Action callback) : ITimer
        {
            private long _due;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = clock.GetTimestamp() + dueTime.Ticks;
                return true;
            }
            public void Fire()
            {
                if (clock.GetTimestamp() >= _due)
                    callback();
            }
            public void Dispose() => clock._deadline = null;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }

        public void Advance(TimeSpan time)
        {
            Interlocked.Add(ref _ticks, time.Ticks);
            _deadline?.Fire();
        }

        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            if (period == Timeout.InfiniteTimeSpan)
            {
                Check(_deadline == null, "one active profiling deadline");
                _deadline = new Deadline(this, () => callback(state));
                _deadline.Change(dueTime, period);
                return _deadline;
            }
            if (Running)
                throw new InvalidOperationException("Two active recording timers");
            _tick = () => callback(state);
            return this;
        }

        public void Tick()
        {
            Advance(TimeSpan.FromSeconds(1));
            _tick();
        }
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => _tick = null;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class TestWriter(string path, Action beforeRow) :
        StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
    {
        public override void WriteLine(string value)
        {
            if (Application.Current.Dispatcher.CheckAccess())
                throw new InvalidOperationException("CSV write on the dispatcher");
            if (!value.StartsWith("utc,", StringComparison.Ordinal))
                beforeRow();
            base.WriteLine(value);
        }
    }

    private sealed class WriteGate : IDisposable
    {
        private readonly ManualResetEventSlim _release = new();
        public volatile bool Entered;

        public void Block()
        {
            Entered = true;
            if (!_release.Wait(Watchdog))
                throw new TimeoutException("Test did not release the writer");
        }

        public void Release() => _release.Set();
        public void Dispose() => _release.Dispose();
    }

    private static void Until(Func<bool> ready, string operation)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (elapsed.Elapsed > Watchdog)
                throw new TimeoutException(operation);
            Pump(10);
        }
    }

    // These WPF integration checks run in their own process. Inspect the actual
    // subscriptions, since a detached flag alone would hide a leaked handler.
    private static Action<ScanMeasurement> Measurements =>
        (Action<ScanMeasurement>)typeof(Scannable).GetField(nameof(Scannable.Measured),
            BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

    private static (DispatcherTimer Heartbeat, AllocationSampler Listener) Sources(PerformanceLog log)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object session = typeof(PerformanceLog).GetField("_session", flags).GetValue(log);
        return ((DispatcherTimer)session.GetType().GetField("_heartbeat", flags).GetValue(session),
            ((AllocationCapture)session.GetType().GetProperty("Capture").GetValue(session)).Listener);
    }

    // Other profilers can keep the runtime provider enabled. Check whether
    // this specific listener still receives newly created sources instead.
    private static bool Listening(AllocationSampler listener)
    {
        string name = $"RecordingProbe-{Guid.NewGuid()}";
        bool seen = false;
        void Observe(object sender, EventSourceCreatedEventArgs e) => seen |= e.EventSource.Name == name;
        listener.EventSourceCreated += Observe;
        try
        {
            using var probe = new EventSource(name);
            return seen;
        }
        finally
        {
            listener.EventSourceCreated -= Observe;
        }
    }

    private static void CheckDetached((DispatcherTimer Heartbeat, AllocationSampler Listener) sources)
    {
        Check(!sources.Heartbeat.IsEnabled, "heartbeat stopped");
        Check(Measurements == null, "scanner observer removed");
        Check(sources.Listener == null || !Listening(sources.Listener), "GC listener detached");
    }

    private static string StartRecording(PerformanceLog log)
    {
        log.Toggle();
        Check(log.IsRecording && !log.HasError && Sources(log).Heartbeat.IsEnabled && Sources(log).Listener == null
            && Measurements.GetInvocationList().Length == 1, "one active set of recording sources");
        return Path.Combine(log.OutputFolder, log.Status);
    }

    private static void StopTwice(PerformanceLog log)
    {
        Task writer = log.Completion;
        Check(log.Stop() == writer && log.Stop() == writer && !log.IsRecording, "Stop shares one completion");
        // No pumping here. The same worker must be able to finish during OnExit.
        writer.WaitAsync(Watchdog).GetAwaiter().GetResult();
    }

    private static void CheckClosed(string path)
    {
        string[] files = Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".*csv");
        Check(files.Contains(path) && files.Contains(Path.ChangeExtension(path, "scans.csv")), "both ordinary files exist");
        foreach (string file in files)
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        Console.WriteLine("PASS session CSV files reopened exclusively");
    }

    private static void CheckImmediateStop()
    {
        var clock = new RecordingClock();
        var log = new PerformanceLog(clock);
        string path = StartRecording(log);
        var sources = Sources(log);
        log.RecordScan(TimeSpan.FromMilliseconds(7));
        Measurements(new("BeforeTick", TimeSpan.FromMilliseconds(1), null, false, false));
        StopTwice(log);
        CheckDetached(sources);
        CheckClosed(path);
        string[] rows = File.ReadAllLines(path);
        string[] scans = File.ReadAllLines(Path.ChangeExtension(path, "scans.csv"));
        Check(!File.Exists(Path.ChangeExtension(path, "allocations-001.csv")) &&
            scans[1].EndsWith(",,0") && rows[1].Split(',')[8] != "", "ordinary timing without allocation samples");
        Check(!clock.Running && rows.Length == 2 && rows[1].Split(',')[12] == "7.000" &&
            scans.Length == 2 && scans[1].Contains(",BeforeTick,1,"), "one final interval before the first tick");
    }

    private static void CheckProfilePreference()
    {
        var clock = new RecordingClock();
        var log = new PerformanceLog(clock) { ProfileOnStart = true };
        log.Toggle();
        Check(log.IsProfiling && log.ProfileAction == "Renew (30:00 left)", "automatic profile countdown");
        log.ProfileOnStart.Value = false;
        Check(log.IsProfiling, "preference changes only the next recording");
        _ = log.Stop();
        log.Toggle();
        Until(() => log.IsRecording, "queued ordinary recording");
        Check(!log.IsProfiling && Sources(log).Listener == null, "queued restart respects opt-out");
        log.ProfileOnStart.Value = true;
        Check(!log.IsProfiling, "enabling the preference does not start a capture");
        _ = log.Stop();
        log.Toggle();
        Until(() => log.IsRecording, "queued profiled recording");
        Check(log.IsProfiling, "queued restart respects opt-in");
        log.Profile(false);
        clock.Tick();
        Check(log.IsRecording && !log.IsProfiling, "manual end persists until next session");
        StopTwice(log);
    }

    private static void CheckProfiling()
    {
        var clock = new RecordingClock();
        var log = new PerformanceLog(clock);
        log.Profile(true);
        Check(!log.IsProfiling && !Scannable.MeasureAllocations, "profiling requires Debug");
        var party = GameStub.Create<IParty>(_ => 1);
        var player = GameStub.Create<IPlayer>(_ => party);
        var quest = GameStub.Create<IQuest>(_ => 1);
        var game = GameStub.Create<IGame>(method => method switch
        {
            "get_Quest" => quest,
            "get_Monsters" => new IMonster[quest.Id],
            "get_Player" => player,
            _ => throw new NotSupportedException(method)
        });
        log.SetGame(GameProcessType.MonsterHunterRise, game);
        string path = StartRecording(log);
        Task recording = log.Completion;
        log.Profile(true);
        Check(log.ProfileAction == "Renew (30:00 left)", "initial profiling countdown");
        var first = Sources(log).Listener;
        Check(Listening(first) && Scannable.MeasureAllocations, "active allocation source");
        Measurements(new("Measured", TimeSpan.Zero, 0, false, false));
        clock.Advance(TimeSpan.FromMinutes(9));
        log.Profile(true);
        clock.Advance(TimeSpan.FromMinutes(1));
        Check(first == Sources(log).Listener && Listening(first), "renewal keeps the same listener");
        clock.Tick();
        Until(() =>
        {
            if (!File.Exists(path))
                return false;
            using var reader = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadLine() != null && reader.ReadLine() != null;
        }, "summary during capture");
        quest = GameStub.Create<IQuest>(_ => 2);
        clock.Advance(TimeSpan.FromMinutes(29) - TimeSpan.FromSeconds(1));
        Until(() => !log.IsProfiling, "expired display");
        Check(!Listening(first) && !Scannable.MeasureAllocations && log.IsRecording &&
            log.Elapsed == "00:39:00", "expiry ends only profiling");
        Measurements(new("Ordinary", TimeSpan.Zero, null, false, false));
        log.Profile(true);
        var second = Sources(log).Listener;
        log.Profile(false);
        Check(!Listening(second) && !log.IsProfiling, "manual release");
        log.Profile(true);
        var sources = Sources(log);
        Check(Listening(sources.Listener) && recording == log.Completion && Path.GetFileName(path) == log.Status,
            "new window in the same session");
        clock.Advance(TimeSpan.FromSeconds(2));
        StopTwice(log);
        CheckDetached(sources);
        CheckClosed(path);

        string[] Events(int window) => File.ReadAllLines(Path.ChangeExtension(path, $"allocations-{window:D3}.csv"))
            .Skip(1).Where(line => line.Split(',')[2] != "sample").ToArray();
        Check(Events(1).SequenceEqual(new[]
        {
            "1970-01-01T00:00:00.0000000Z,MonsterHunterRise,start,,",
            "1970-01-01T00:09:00.0000000Z,MonsterHunterRise,renew,,",
            "1970-01-01T00:39:00.0000000Z,MonsterHunterRise,expired,,"
        }) && Events(2).Last().Contains(",disable,") && Events(3).Last().Contains(",stop,"),
            "distinct windows and UTC boundaries across quest change");
        var scans = File.ReadAllLines(Path.ChangeExtension(path, "scans.csv"));
        Check(scans[1].EndsWith(",0,1") && scans[2].EndsWith(",,0"), "measured zero versus disabled");
        var summary = File.ReadAllLines(path);
        Check(summary.Length == 3 && summary[1].Split(',')[4] == "601000.0" &&
            summary[2].Split(',')[4] == "1741000.0" &&
            summary[1].Split(',')[17] == "1" && summary[2].Split(',')[17] == "2", "continuous summary intervals");
    }

    private static void CheckBlockedAllocationWriters()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        int opened = 0;
        bool summaryWritten = false;
        var log = new PerformanceLog(clock, file =>
        {
            if (!file.Contains(".allocations-"))
                return new TestWriter(file, () => Volatile.Write(ref summaryWritten, true));

            Interlocked.Increment(ref opened);
            gate.Block();
            return File.CreateText(file);
        });
        string path = StartRecording(log);
        try
        {
            for (int i = 0; i < 12; i++)
            {
                log.Profile(true);
                if (i < AllocationCapture.MaxWriters)
                {
                    var listener = Sources(log).Listener;
                    log.Profile(false);
                    Check(!Listening(listener), "ended capture releases listener before file drain");
                }
                else
                    Check(!log.IsProfiling && Sources(log).Listener == null && log.ProfileError.Contains("busy"),
                        "busy capture rejected without a listener");
            }
            clock.Tick();
            Until(() => Volatile.Read(ref summaryWritten) && Volatile.Read(ref opened) == AllocationCapture.MaxWriters,
                "ordinary output while allocation opens are blocked");
        }
        finally
        {
            gate.Release();
        }

        Until(() =>
        {
            log.Profile(true);
            return log.IsProfiling;
        }, "profile after blocked writers drain");
        var sources = Sources(log);
        Check(log.ProfileError == "", "recovered capture clears busy warning");
        StopTwice(log);
        CheckDetached(sources);
        CheckClosed(path);
        Check(opened == AllocationCapture.MaxWriters + 1, "bounded allocation writer count");
        for (int i = 1; i <= opened; i++)
        {
            string[] rows = File.ReadAllLines(Path.ChangeExtension(path, $"allocations-{i:D3}.csv"));
            Check(rows[1].Contains(",start,") && rows[^1].Contains(i == opened ? ",stop," : ",disable,"),
                "accepted windows preserve file boundaries");
        }
    }

    private static void CheckHistoryReporter()
    {
        using var sink = new WriteGate();
        using var writer = new WriteGate();
        var messages = new ConcurrentQueue<string>();
        var log = new PerformanceLog(new RecordingClock(), path => new TestWriter(path, writer.Block),
            historySink: message =>
            {
                messages.Enqueue(message);
                sink.Block();
                throw new IOException("history sink");
            });
        try
        {
            string first = StartRecording(log);
            WildsTrace.Current!.Damage.RejectNpc();
            Task closing = log.Stop();
            log.Toggle();
            Check(log.RestartPending, "restart queued behind recording writer");
            writer.Release();
            Until(() => sink.Entered && log.IsRecording, "restart while history sink is blocked");
            Check(closing.IsCompletedSuccessfully, "history sink does not hold Stop");
            CheckClosed(first);
            string next = Path.Combine(log.OutputFolder, log.Status);
            for (int i = 0; i < 3; i++)
            {
                WildsTrace.Current!.Damage.RejectNpc();
                StopTwice(log);
                CheckClosed(next);
                log.Toggle();
                Until(() => log.IsRecording, "dispatcher restarted recording");
                next = Path.Combine(log.OutputFolder, log.Status);
            }
            WildsTrace.Current!.Damage.RejectNpc();
            WildsTrace.Current!.Damage.RejectNpc();
            log.StopForExit();
            Check(log.Completion.IsCompletedSuccessfully && messages.Count == 1,
                "one blocked history worker across restarts and exit");
            CheckClosed(next);
        }
        finally
        {
            writer.Release();
            sink.Release();
        }
        Until(() => messages.Count >= 2, "history drain after sink exception");
        Check(messages.Count == 2 && messages.Last().EndsWith("=2", StringComparison.Ordinal),
            "only the latest waiting history batch survives");
    }

    private static void CheckBlockedReporter()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var reports = new ConcurrentQueue<string>();
        int active = 0, overlaps = 0;
        bool summaryWritten = false;
        var log = new PerformanceLog(clock, file => file.Contains(".allocations-")
            ? throw new IOException("capture unavailable")
            : new TestWriter(file, () => Volatile.Write(ref summaryWritten, true)), message =>
        {
            if (Interlocked.Increment(ref active) > 1)
                Interlocked.Increment(ref overlaps);
            try
            {
                reports.Enqueue(message);
                gate.Block();
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });

        string path = StartRecording(log);
        try
        {
            for (int i = 1; i <= 12; i++)
            {
                log.Profile(true);
                Until(() => log.ProfileError.Contains($"allocations-{i:D3}.csv"), "independent UI error");
                if (i == 1)
                    Until(() => gate.Entered, "first report blocked");
            }
            clock.Tick();
            Until(() => Volatile.Read(ref summaryWritten), "summary while reporter is blocked");
            Check(log.IsRecording && reports.Count == 1 && Volatile.Read(ref active) == 1,
                "one blocked reporter across twelve retries");
            var elapsed = Stopwatch.StartNew();
            log.StopForExit();
            Check(elapsed.Elapsed < TimeSpan.FromSeconds(2) && log.Completion.IsCompletedSuccessfully,
                "stalled reporter cannot hold up shutdown");
        }
        finally
        {
            gate.Release();
        }

        Until(() => reports.Count >= 2 && Volatile.Read(ref active) == 0, "drain coalesced report");
        Check(reports.Count == 2 && reports.First().Contains("allocations-001.csv") &&
            reports.Last().Contains("allocations-012.csv") && reports.Last().Contains("10 suppressed") &&
            Volatile.Read(ref overlaps) == 0, "bounded backlog preserves latest filename and suppression count");
        CheckClosed(path);
        string next = StartRecording(log);
        log.Profile(true);
        Until(() => reports.Count >= 3, "reporter recovery");
        StopTwice(log);
        Check(reports.Count == 3 && reports.Last().Contains(Path.GetFileNameWithoutExtension(next)) &&
            !reports.Last().Contains("suppressed"), "new failures reported after recovery");
    }

    private static void CheckProfileFailure()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var log = new PerformanceLog(clock, file =>
        {
            if (!file.Contains(".allocations-"))
                return File.CreateText(file);
            gate.Block();
            throw new IOException("profile open");
        });
        string path = StartRecording(log);
        log.Profile(true);
        var listener = Sources(log).Listener;
        gate.Release();
        Until(() => log.ProfileError.Contains("profile open"), "visible allocation error");
        Check(log.IsRecording && !log.HasError && !log.IsProfiling && Sources(log).Listener == null &&
            !Scannable.MeasureAllocations && !Listening(listener), "allocation failure isolated");
        log.RecordScan(TimeSpan.FromMilliseconds(3));
        StopTwice(log);
        Check(File.ReadAllLines(path)[1].Split(',')[12] == "3.000", "summary survives allocation failure");
    }

    private class GameStub : DispatchProxy
    {
        private Func<string, object> _read;

        public static T Create<T>(Func<string, object> read) where T : class
        {
            T proxy = Create<T, GameStub>();
            ((GameStub)(object)proxy)._read = read;
            return proxy;
        }

        protected override object Invoke(MethodInfo method, object[] args) => _read(method.Name);
    }

    private static void CheckRestartDuringWrite()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var log = new PerformanceLog(clock, path => new TestWriter(path, gate.Block));
        int monsters = 2, partySize = 1;
        var party = GameStub.Create<IParty>(_ => partySize);
        var player = GameStub.Create<IPlayer>(_ => party);
        var game = GameStub.Create<IGame>(method => method switch
        {
            "get_Monsters" => new IMonster[monsters],
            "get_Player" => player,
            _ => throw new NotSupportedException(method)
        });
        log.SetGame(GameProcessType.MonsterHunterRise, game);
        string first = StartRecording(log);
        var sources = Sources(log);
        log.RecordScan(TimeSpan.FromMilliseconds(2));
        clock.Tick();
        try
        {
            Until(() => gate.Entered, "first tick blocked in the writer");
            clock.Advance(TimeSpan.FromMilliseconds(300));
            log.RecordScan(TimeSpan.FromMilliseconds(6));
            Action<ScanMeasurement> oldObserver = Measurements;
            WildsTrace.Current.Candidate(new(7), 1, WildsReason.MagicUnavailable);
            oldObserver(new("DuringWrite", TimeSpan.Zero, 0, false, false));
            (monsters, partySize) = (1, 3);
            Task closing = log.Stop();
            (monsters, partySize) = (4, 2);
            Check(log.Stop() == closing && !closing.IsCompleted, "Stop does not wait for a blocked write");
            clock.Advance(TimeSpan.FromSeconds(5));
            CheckDetached(sources);
            log.SetGame(GameProcessType.MonsterHunterWorld);
            log.Toggle();
            log.Toggle();
            Check(!log.RestartPending && !log.IsRecording, "pending restart can be cancelled");
            log.Toggle();
            log.RecordScan(TimeSpan.FromMilliseconds(99));
            oldObserver(new("Late", TimeSpan.Zero, 0, false, false));
            Check(log.RestartPending && !log.IsRecording && !clock.Running && log.Completion == closing,
                "restart waits for prior files to close");
            CheckDetached(sources);
        }
        finally
        {
            gate.Release();
        }

        Until(() => log.IsRecording, "queued restart");
        string second = Path.Combine(log.OutputFolder, log.Status);
        Check(first != second && !log.RestartPending && Measurements.GetInvocationList().Length == 1,
            "one new session after drain");
        CheckClosed(first);
        log.RecordScan(TimeSpan.FromMilliseconds(8));
        Measurements(new("NewSession", TimeSpan.Zero, 0, false, false));
        Pump(20);
        Check(log.IsRecording && Path.GetFileName(second) == log.Status, "old worker cannot reset new status");
        StopTwice(log);
        CheckClosed(second);
        string[] rows = File.ReadAllLines(first);
        string[] next = File.ReadAllLines(second);
        Check(EventCsv.Expand(File.ReadAllLines(Path.ChangeExtension(first, "events.csv")).Last())
            .EndsWith(",Candidate,MagicUnavailable,1") && !File.Exists(Path.ChangeExtension(second, "events.csv")),
            "candidate during blocked write drains only to the closing session");
        Check(rows.Length == 3 && rows[1].Split(',')[12] == "2.000" && rows[2].Split(',')[12] == "6.000" &&
            rows[2].Split(',')[1] == "MonsterHunterRise", "full tick and final partial tick each appear once");
        Check(rows[1].Split(',')[4] == "1000.0" && rows[2].Split(',')[4] == "300.0",
            "final interval ends at Stop, excluding the five-second drain");
        Check(rows[1].Split(',')[17..19].SequenceEqual(new[] { "2", "1" }) &&
            rows[2].Split(',')[17..19].SequenceEqual(new[] { "1", "3" }),
            "monster and party counts reflect the tick and Stop, not later changes");
        Check(next[1].Split(',')[17..19].SequenceEqual(new[] { "-1", "-1" }), "unavailable game counts");
        Check(next.Length == 2 && next[1].Split(',')[1] == "MonsterHunterWorld" && next[1].Split(',')[12] == "8.000",
            "new recording only receives new scans");
        string[] oldMethods = File.ReadAllLines(Path.ChangeExtension(first, "scans.csv"));
        string[] newMethods = File.ReadAllLines(Path.ChangeExtension(second, "scans.csv"));
        Check(oldMethods.Length == 2 && oldMethods[1].Contains(",DuringWrite,1,") &&
            newMethods.Length == 2 && newMethods[1].Contains(",NewSession,1,"), "no late or cross-session methods");
    }

    private static void CheckWriteFailure(bool failOnOpen, bool queueRestart = false)
    {
        var clock = new RecordingClock();
        var errors = new ConcurrentQueue<string>();
        using var gate = new WriteGate();
        bool fail = true;
        TextWriter Open(string path)
        {
            if (fail && failOnOpen && path.EndsWith(".scans.csv", StringComparison.Ordinal))
            {
                gate.Block();
                throw new IOException("second open");
            }
            if (path.EndsWith(".scans.csv", StringComparison.Ordinal) || path.Contains(".allocations-"))
                return File.CreateText(path);
            return new TestWriter(path, () =>
            {
                if (fail && !failOnOpen)
                {
                    if (queueRestart)
                        gate.Block();
                    throw new IOException("mid-write");
                }
            });
        }

        var log = new PerformanceLog(clock, Open, errors.Enqueue,
            historySink: _ => throw new IOException("history sink"));
        string first = StartRecording(log);
        WildsTrace.Current!.Damage.RejectNpc();
        log.Profile(true);
        var sources = Sources(log);
        if (failOnOpen)
            gate.Release();
        else
        {
            sources.Listener.Record("Synthetic");
            clock.Tick();
        }
        if (queueRestart)
        {
            try
            {
                Until(() => gate.Entered, "blocked write before failure");
                _ = log.Stop();
                log.Toggle();
                Check(log.RestartPending, "restart queued before failure");
                fail = false;
            }
            finally
            {
                gate.Release();
            }
        }
        Until(() => !errors.IsEmpty, "observe writer failure");
        Check(log.HasError && !log.RestartPending && log.Status.Contains(Path.GetFileName(first)),
            "failed recording stays visible until explicit retry");
        string reason = failOnOpen ? "second open" : "mid-write";
        Check(!clock.Running && !log.IsRecording && log.Completion.IsFaulted &&
            errors.Count == 1 && errors.Single().Contains(reason) && log.Status == errors.Single(), $"one error for {reason}");
        CheckDetached(sources);
        if (failOnOpen)
        {
            using var partial = File.Open(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        else
        {
            CheckClosed(first);
            Check(File.ReadAllText(Path.ChangeExtension(first, "allocations-001.csv")).Contains("Synthetic") &&
                log.ProfileError == "", "summary failure leaves allocation output intact");
        }

        fail = false;
        CheckRecovery(log, errors);
    }

    private static void CheckRecovery(PerformanceLog log, ConcurrentQueue<string> errors)
    {
        string path = StartRecording(log);
        log.RecordScan(TimeSpan.FromMilliseconds(11));
        StopTwice(log);
        CheckClosed(path);
        Check(errors.Count == 1 && File.ReadAllLines(path)[1].Split(',')[12] == "11.000",
            "retry succeeds without repeating the error");
    }

    private static void CheckExitTimeout()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var errors = new ConcurrentQueue<string>();
        var log = new PerformanceLog(clock, path => new TestWriter(path, gate.Block), errors.Enqueue);
        string first = StartRecording(log);
        var sources = Sources(log);
        try
        {
            clock.Tick();
            Until(() => gate.Entered, "blocked exit write");
            _ = log.Stop();
            log.Toggle();
            log.StopForExit(TimeSpan.Zero);
            Until(() => !errors.IsEmpty, "timeout report");
            Check(!log.Completion.IsCompleted && !log.RestartPending && errors.Count == 1 &&
                errors.Single().Contains("incomplete") && errors.Single().Contains("Timed out"), "exit timeout cancels restart and reports incomplete output");
            CheckDetached(sources);
        }
        finally
        {
            gate.Release();
        }

        log.Completion.WaitAsync(Watchdog).GetAwaiter().GetResult();
        CheckClosed(first);
        Pump(20);
        Check(log.HasError && !log.IsRecording && log.Status == errors.Single(), "late completion preserves timeout warning");
        CheckRecovery(log, errors);
    }

    private sealed class FailingStopWriter(string path) : StreamWriter(path)
    {
        public override void Write(string value)
        {
            if (value.Contains(",stop,"))
                throw new IOException("final allocation write");
            base.Write(value);
        }
    }

    private static void CheckProfileFailureOnRestart()
    {
        var errors = new ConcurrentQueue<string>();
        var log = new PerformanceLog(new RecordingClock(), file => file.Contains(".allocations-")
            ? new FailingStopWriter(file) : File.CreateText(file), errors.Enqueue);
        string path = StartRecording(log);
        log.Profile(true);
        _ = log.Stop();
        log.Toggle();
        Until(() => log.IsRecording && !errors.IsEmpty, "restart after failed final allocation write");
        Check(log.ProfileError == errors.Single() && log.ProfileError.Contains("final allocation write") &&
            Path.GetFileName(path) != log.Status && !log.HasError, "queued restart preserves allocation warning");
        StopTwice(log);
        Check(errors.Count == 1, "restart does not repeat the allocation report");
    }

    private static void CheckRecordingAtShutdown()
    {
        Application app = Application.Current;
        var errors = new ConcurrentQueue<string>();
        var log = new PerformanceLog(open: file => file.Contains(".allocations-")
            ? new FailingStopWriter(file) : File.CreateText(file), report: errors.Enqueue);
        string path = StartRecording(log);
        log.Profile(true);
        var sources = Sources(log);
        log.RecordScan(TimeSpan.FromMilliseconds(17));
        Measurements(new("FinalScan", TimeSpan.Zero, 0, false, false));
        bool finishedOnExit = false;
        app.Exit += (_, _) =>
        {
            var elapsed = Stopwatch.StartNew();
            log.StopForExit();
            finishedOnExit = elapsed.Elapsed < TimeSpan.FromSeconds(4) && log.Completion.IsCompletedSuccessfully &&
                !log.HasError && !log.IsRecording && errors.Count == 1;
        };
        app.Dispatcher.BeginInvoke(app.Shutdown);
        app.Run();
        Check(finishedOnExit && app.Dispatcher.HasShutdownFinished, "active recording closed during WPF shutdown");
        Check(errors.Single() == log.ProfileError && log.ProfileError.Contains("final allocation write") &&
            log.ProfileError.Contains(Path.GetFileName(Path.ChangeExtension(path, "allocations-001.csv"))),
            "one named allocation failure reported without pumping on exit");
        CheckDetached(sources);
        CheckClosed(path);
        Check(File.ReadAllLines(path).Skip(1).Count(row => row.Split(',')[12] == "17.000") == 1 &&
            File.ReadAllLines(Path.ChangeExtension(path, "scans.csv")).Count(row => row.Contains(",FinalScan,1,")) == 1,
            "WPF exit preserved the final summary and scanner data");
    }
}
