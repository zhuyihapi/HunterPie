using HunterPie.Core.Domain;
using HunterPie.UI.Diagnostics;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private static void CheckConcurrentSnapshots()
    {
        const int rounds = 48, calls = 1024;
        using var barrier = new Barrier(3);
        using var samples = new AllocationSampler();
        var counters = new PerformanceCounters();
        using var rows = new StringWriter();
        Task Produce() => Task.Factory.StartNew(() =>
        {
            for (int i = 0; i < rounds; i++)
            {
                if (!barrier.SignalAndWait(Watchdog))
                    throw new TimeoutException();
                for (int j = 0; j < calls; j++)
                {
                    counters.RecordMethod(new("Fast", TimeSpan.FromTicks(10), null, false, false));
                    samples.Record("FastType");
                }
            }
        }, TaskCreationOptions.LongRunning);
        Task a = Produce(), b = Produce();
        long ticks = 0;
        void Drain()
        {
            counters.Take("utc", "Rise", rows);
            var batch = samples.Take();
            ticks += batch.Samples.Values.Sum();
        }
        for (int i = 0; i < rounds; i++)
        {
            if (!barrier.SignalAndWait(Watchdog))
                throw new TimeoutException();
            if (i == 24)
                counters.RecordMethod(new("Slow", TimeSpan.FromMilliseconds(333), null, true, true));
            Drain();
        }
        Task.WhenAll(a, b).WaitAsync(Watchdog).GetAwaiter().GetResult();
        counters.Stop();
        samples.Freeze();
        Drain();
        var methods = rows.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(row => row.Split(',')).ToArray();
        Check(methods.Where(m => m[2] == "Fast").Sum(m => long.Parse(m[3])) == rounds * calls * 2 &&
            ticks == rounds * calls * 2, "concurrent method and allocation counts reconcile after final drain");
        var slow = methods.Single(m => m[2] == "Slow");
        Check(slow[3] == "1" && slow[5] == "1" && slow[8] == "333.000", "single rare slow failure survives snapshots");

        for (int i = 0; i < 10000; i++)
            samples.Record("ignored");
        Check(samples.Take().Samples.Count == 0, "frozen allocation source rejects late producers");
        using var flood = new AllocationSampler();
        for (int i = 0; i < 10000; i++)
            flood.Record($"Type-{i}");
        flood.Record(new string('x', PerformanceCounters.MaxKeyLength + 1));
        flood.Record("Type-0");
        var snapshot = flood.Take();
        using var output = new StringWriter();
        snapshot.Write("utc", "game", output);
        Check(snapshot.Samples.Count == AllocationSampler.MaxTypes && snapshot.Samples["Type-0"] == 2 &&
            snapshot.Lost == 10001 - AllocationSampler.MaxTypes &&
            output.ToString().Contains($",type_loss,,{snapshot.Lost}"), "allocation key flood reconciles with exported loss");
    }

    private static void CheckSlowScannerFile()
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var log = new PerformanceLog(clock, file => file.EndsWith(".scans.csv")
            ? new TestWriter(file, gate.Block) : File.CreateText(file));
        string path = StartRecording(log);
        Measurements(new("First", TimeSpan.Zero, null, false, false));
        clock.Tick();
        const int count = 20000;
        try
        {
            Until(() => gate.Entered, "scanner writer blocked");
            var producer = Task.Run(() =>
            {
                for (int i = 0; i < count; i++)
                {
                    Measurements(new($"Method{i}", TimeSpan.Zero, null, false, false));
                    log.RecordScan(TimeSpan.FromMilliseconds(1));
                }
                Measurements(new("Rare", TimeSpan.FromMilliseconds(99), null, false, true));
            });
            for (int i = 0; i < count; i++)
            {
                log.RecordFrame(TimeSpan.FromMilliseconds(i));
                log.RecordSettings(TimeSpan.Zero, true);
            }
            producer.WaitAsync(Watchdog).GetAwaiter().GetResult();
            for (int i = 0; i < 12; i++)
                clock.Tick();
            Check(log.IsRecording, "scan and UI producers run during blocked scanner writes");
        }
        finally
        {
            gate.Release();
        }
        StopTwice(log);
        var rows = File.ReadAllLines(path).Skip(1).Select(s => s.Split(',')).ToArray();
        var scans = File.ReadAllLines(Path.ChangeExtension(path, "scans.csv")).Skip(1)
            .Select(s => s.Split(',')).ToArray();
        int losses = count - (PerformanceCounters.MaxMethods - PerformanceCounters.ReservedMethods);
        Check(scans.Length <= PerformanceCounters.MaxMethods + 2 &&
            scans.Single(s => s[2] == "[other]")[3] == losses.ToString() &&
            scans.Sum(s => int.Parse(s[3])) == count + 2 && rows.Sum(s => int.Parse(s[^2])) == losses &&
            scans.Single(s => s[2] == "Rare")[8] == "99.000", "bounded scanner keys retain spikes and account for overflow");
        Check(rows.Sum(s => int.Parse(s[11])) == count && rows.Sum(s => int.Parse(s[14])) == count &&
            rows.Sum(s => int.Parse(s[24])) == count - 1 && rows.Sum(s => int.Parse(s[^1])) == 11 &&
            rows[1][4] == "12000.0", "one coalesced interval preserves actual elapsed time and UI totals");
    }

    private sealed class FlushWriter(string path) : StreamWriter(path)
    {
        public int Flushes, Rows;
        public override void WriteLine(string value)
        {
            base.WriteLine(value);
            if (!value.StartsWith("utc,"))
                Interlocked.Increment(ref Rows);
        }

        public override void Flush()
        {
            base.Flush();
            Interlocked.Increment(ref Flushes);
        }
    }

    private static void CheckFlushCadence()
    {
        var clock = new RecordingClock();
        FlushWriter summary = null, scans = null;
        var log = new PerformanceLog(clock, file => file.EndsWith(".scans.csv")
            ? scans = new FlushWriter(file) : summary = new FlushWriter(file));
        string path = StartRecording(log);
        for (int i = 1; i <= 5; i++)
        {
            Measurements(new("Tick", TimeSpan.Zero, null, false, false));
            clock.Tick();
            Until(() => summary != null && Volatile.Read(ref summary.Rows) == i, "one row per tick");
            if (i == 4)
                Check(summary.Flushes == 1 && scans.Flushes == 0, "no per-second flush after header");
        }
        Until(() => Volatile.Read(ref summary.Flushes) == 2, "five-second batch");
        Check(scans.Flushes == 1, "scanner flush follows summary cadence");
        clock.Advance(TimeSpan.FromMilliseconds(250));
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        Check(summary.Flushes == 3 && scans.Flushes == 2, "manual flush includes partial interval");
        clock.Advance(TimeSpan.FromSeconds(6));
        clock.Tick();
        Until(() => Volatile.Read(ref summary.Flushes) == 4, "delayed flush");
        StopTwice(log);
        var rows = File.ReadAllLines(path);
        Check(rows.Length == 9 && rows[6].Split(',')[4] == "250.0" && rows[7].Split(',')[4] == "7000.0" &&
            scans.Flushes >= 4 && summary.Flushes >= 5, "delayed interval and Stop flush");
    }

    private static void CheckAllocationFlushFailure(bool disable)
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        var errors = new ConcurrentQueue<string>();
        FlushWriter summary = null;
        var log = new PerformanceLog(clock, file =>
        {
            if (file.Contains(".allocations-"))
            {
                gate.Block();
                throw new IOException("gated allocation open");
            }
            if (file.EndsWith(".scans.csv"))
                return File.CreateText(file);
            return summary = new FlushWriter(file);
        }, errors.Enqueue);
        string path = StartRecording(log);
        log.Profile(true);
        Task flush;
        try
        {
            Until(() => gate.Entered, "gated allocation open");
            if (disable)
                log.Profile(false);
            flush = log.FlushAsync();
            Until(() => summary != null && Volatile.Read(ref summary.Flushes) == 2, "forced summary flush");
            Check(!flush.IsCompleted, "flush waits for active or draining allocation file");
        }
        finally
        {
            gate.Release();
        }
        try
        {
            flush.WaitAsync(Watchdog).GetAwaiter().GetResult();
            throw new InvalidOperationException("allocation failure incorrectly acknowledged");
        }
        catch (IOException ex) when (ex.Message.Contains("gated allocation open"))
        {
            Check(true, disable ? "draining window faults flush" : "active window faults flush");
        }

        Until(() => !errors.IsEmpty && log.ProfileError.Contains("gated allocation open"), "visible flush failure");
        log.RecordScan(TimeSpan.FromMilliseconds(43));
        clock.Tick();
        Until(() => Volatile.Read(ref summary.Rows) == 2, "ordinary summary after faulted flush");
        StopTwice(log);
        Check(errors.Count == 1 && !log.HasError && File.ReadAllLines(path)[2].Contains(",1,43.000,43.000,"),
            "one allocation error and continued summary output");
    }

    private static void CheckAllocationBacklog(bool stopPending)
    {
        var clock = new RecordingClock();
        using var gate = new WriteGate();
        FlushWriter summary = null;
        var log = new PerformanceLog(clock, file =>
        {
            if (file.Contains(".allocations-"))
            {
                gate.Block();
                return File.CreateText(file);
            }
            if (file.EndsWith(".scans.csv"))
                return File.CreateText(file);
            return summary = new FlushWriter(file);
        });
        string path = StartRecording(log);
        log.Profile(true);
        Task flush, followUp;
        try
        {
            Until(() => gate.Entered, "allocation writer blocked");
            var listener = Sources(log).Listener;
            for (int i = 1; i <= 12; i++)
            {
                listener.Record("Synthetic");
                clock.Tick();
                Until(() => summary != null && Volatile.Read(ref summary.Rows) == i, "ordinary summary under allocation pressure");
            }
            for (int i = 0; i < 20; i++)
                log.Profile(true);
            flush = log.FlushAsync();
            Until(() => Volatile.Read(ref summary.Rows) == 13, "forced summary under allocation pressure");
            log.RecordScan(TimeSpan.FromMilliseconds(77));
            followUp = log.FlushAsync();
            Check(!flush.IsCompleted && followUp != flush && followUp == log.FlushAsync(),
                "later callers share only the unsealed follow-up snapshot");
            if (stopPending)
                _ = log.Stop();
            else
                log.Profile(false);
            Check(!Listening(listener) && log.ProfileError == "", "terminal marker retains reserved capacity");
        }
        finally
        {
            gate.Release();
        }
        followUp.WaitAsync(Watchdog).GetAwaiter().GetResult();
        using (var reader = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            Check(flush.IsCompletedSuccessfully && reader.ReadToEnd().Contains(",1,77.000,77.000,"),
                stopPending ? "Stop drains the pending follow-up" : "follow-up includes intervening scan before another tick or Stop");
        StopTwice(log);
        var rows = File.ReadAllLines(Path.ChangeExtension(path, "allocations-001.csv")).Skip(1).ToArray();
        Check(rows[0].Contains(",start,") && rows[^1].Contains(stopPending ? ",stop," : ",disable,") &&
            rows.Where(r => r.Contains(",sample,\"Synthetic\",")).Sum(r => int.Parse(r.Split(',')[4])) == 12 &&
            rows.Single(r => r.Contains(",sample_merge,,")).EndsWith(",9") &&
            rows.Count(r => r.Contains(",renew,")) == 2 &&
            rows.Single(r => r.Contains(",renew_loss,,")).EndsWith(",18"),
            "coalesced samples, renewal losses and terminal boundary reconcile");
    }
}
