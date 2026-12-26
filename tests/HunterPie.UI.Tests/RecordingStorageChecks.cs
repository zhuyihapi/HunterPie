using HunterPie.UI.Diagnostics;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Program
{
    private static void CheckRecordingStorage()
    {
        var folder = Directory.CreateTempSubdirectory("hp-recording-");
        try
        {
            CheckScanCsv(folder.CreateSubdirectory("scan-format").FullName);
            CheckIncidents(folder.CreateSubdirectory("incidents").FullName);
            CheckWildsWidgetVisibility();
            CheckWildsRecording(folder.CreateSubdirectory("wilds").FullName);
            CheckRotation(folder.CreateSubdirectory("rotation").FullName, false);
            CheckRotation(folder.CreateSubdirectory("trace-rotation").FullName, true);
            CheckUtf8Boundary(folder.CreateSubdirectory("utf8").FullName);
            CheckFullRecording(folder.CreateSubdirectory("active").FullName);
            CheckRetention(folder.CreateSubdirectory("age").FullName, true, false);
            CheckRetention(folder.CreateSubdirectory("size").FullName, false, true);
            CheckRetention(folder.CreateSubdirectory("both").FullName, true, true);
            CheckProtectedFiles(folder.CreateSubdirectory("protected").FullName);
            CheckCapacity(folder.CreateSubdirectory("capacity").FullName);
            CheckPressurePlan(folder.CreateSubdirectory("impossible").FullName, false);
            CheckPressurePlan(folder.CreateSubdirectory("feasible").FullName, true);
            CheckChangedSize(folder.CreateSubdirectory("moved").FullName, true);
            CheckChangedSize(folder.CreateSubdirectory("grown").FullName, false);
            CheckLockedIndex(folder.CreateSubdirectory("locked-index").FullName);
            CheckLockedPressure(folder.CreateSubdirectory("locked-pressure").FullName);
            CheckStorageFailure(folder.CreateSubdirectory("denied").FullName, true);
            CheckStorageFailure(folder.CreateSubdirectory("full").FullName, false);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string[] Reassemble(string path, string stream)
    {
        string id = Path.GetFileNameWithoutExtension(path);
        var index = File.ReadAllLines(Path.ChangeExtension(path, "hp-session"));
        Check(index[0].StartsWith($"HunterPie/1|{id}|") && index[^1].StartsWith("C|"), "session identity and completion");
        var rows = new List<string>();
        string header = null;
        int number = 0;
        foreach (string line in index.Where(l => l.StartsWith($"S|{stream}|")))
        {
            string[] fields = line.Split('|');
            int sequence = int.Parse(fields[2]);
            string file = Path.Combine(Path.GetDirectoryName(path), RecordingStore.SegmentName(id, stream, sequence));
            string[] contents = File.ReadAllLines(file);
            header ??= contents[0];
            if (sequence != ++number || contents[0] != header || (!header.StartsWith("utc,") && header != EventCsv.Compact) ||
                new FileInfo(file).Length != long.Parse(fields[5]) ||
                DateTimeOffset.ParseExact(fields[3], "O", CultureInfo.InvariantCulture).Offset != TimeSpan.Zero ||
                DateTimeOffset.ParseExact(fields[4], "O", CultureInfo.InvariantCulture).Offset != TimeSpan.Zero)
                throw new InvalidDataException(line);
            rows.AddRange(contents.Skip(1));
        }
        Check(number > 1, $"multiple ordered {stream} segments with UTC boundaries and headers");
        return rows.ToArray();
    }

    private static void CheckRotation(string folder, bool trace)
    {
        var clock = new RecordingClock();
        var limits = RecordingLimits.Default with { SegmentBytes = 100 };
        var log = new PerformanceLog(clock, limits: limits, folder: folder);
        log.TraceOnStart.Value = trace;
        string path = StartRecording(log);
        log.TraceOnStart.Value = !trace;
        for (int window = 1; window <= 2; window++)
        {
            log.Profile(true);
            var listener = Sources(log).Listener;
            for (int i = 1; i <= 3; i++)
            {
                int id = (window - 1) * 3 + i;
                clock.Advance(TimeSpan.FromSeconds(1));
                log.RecordScan(TimeSpan.FromMilliseconds(id));
                Measurements(new($"Scan{id}", TimeSpan.FromMilliseconds(id), null, false, false));
                listener.Record($"Synthetic{i}");
                log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
            }
            log.Profile(false);
        }
        StopTwice(log);
        var summary = Reassemble(path, "summary");
        CheckSummary([File.ReadLines(path).First(), .. summary], trace || log.TraceOverride);
        var scans = Reassemble(path, "scans");
        Check(summary.Length == 7 && summary.Take(6).Select(row => row.Split(',')[12])
            .SequenceEqual(Enumerable.Range(1, 6).Select(i => $"{i}.000")) &&
            scans.Select(row => row.Split(',')[2]).SequenceEqual(Enumerable.Range(1, 6).Select(i => $"Scan{i}")),
            "oversized rows stay whole and in order across rotation");
        for (int window = 1; window <= 2; window++)
        {
            var rows = Reassemble(path, $"allocations-{window:D3}");
            Check(rows[0].Contains(",start,") && rows[^1].Contains(",disable,") &&
                rows.Where(row => row.Contains("Synthetic")).Select(row => row.Split(',')[3])
                .SequenceEqual(new[] { "\"Synthetic1\"", "\"Synthetic2\"", "\"Synthetic3\"" }),
                "allocation window survives rotation without duplicate samples");
        }
    }

    private static void CheckUtf8Boundary(string folder)
    {
        var clock = new RecordingClock();
        string id = $"HunterPie-{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        string path = Path.Combine(folder, id + ".csv");
        const string header = "utc,game", row = "0,狩猎";
        int limit = Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, header, row, row, ""));
        var store = new RecordingStore(folder, id, clock, RecordingLimits.Default with { SegmentBytes = limit }, File.CreateText);
        using (var writer = store.Open(path))
        {
            writer.WriteLine(header);
            writer.WriteLine(row);
            writer.WriteLine(row);
            writer.WriteLine(row);
        }
        store.Finish();
        Check(new FileInfo(path).Length == limit && File.ReadAllLines(path).Length == 3 &&
            Reassemble(path, "summary").SequenceEqual(new[] { row, row, row }),
            "UTF-8 budget includes repeated headers and line endings");
    }

    private static void CheckFullRecording(string folder)
    {
        var clock = new RecordingClock();
        var errors = new ConcurrentQueue<string>();
        var limits = RecordingLimits.Default with { SegmentBytes = 700, TotalBytes = 4096 };
        var log = new PerformanceLog(clock, report: errors.Enqueue, limits: limits, folder: folder);
        string path = StartRecording(log);
        int accepted = 0;
        try
        {
            for (; accepted < 80; accepted++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                log.RecordScan(TimeSpan.FromMilliseconds(2));
                log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
            }
        }
        catch (RecordingFullException)
        {
            // The failed request must not acknowledge an unwritten row.
        }
        Until(() => log.HasError && !errors.IsEmpty, "active recording hit budget");
        Check(accepted > 1 && accepted < 80 && errors.Count == 1 && !log.IsRecording &&
            log.Completion.IsFaulted && File.ReadAllLines(Path.ChangeExtension(path, "hp-session"))[^1].EndsWith("|incomplete") &&
            Directory.GetFiles(folder).Sum(file => new FileInfo(file).Length) <= limits.TotalBytes &&
            Reassemble(path, "summary").Length == accepted, "active-only budget preserves every acknowledged summary");
        CheckRecovery(log, errors);
    }

    private static string Fixture(string folder, RecordingClock clock, int bytes = 1000,
        RecordingLimits limits = null, bool complete = true)
    {
        string id = $"HunterPie-{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        string path = Path.Combine(folder, id + ".csv");
        var store = new RecordingStore(folder, id, clock, limits ?? RecordingLimits.Default, File.CreateText);
        using (var writer = store.Open(path))
        {
            writer.WriteLine("utc,game");
            writer.WriteLine(new string('x', bytes));
        }
        if (complete)
            store.Finish();
        return path;
    }

    private static void CheckRetention(string folder, bool age, bool budget)
    {
        var clock = new RecordingClock();
        string oldest = Fixture(folder, clock);
        clock.Advance(TimeSpan.FromDays(age ? 8 : 1));
        string next = Fixture(folder, clock);
        clock.Advance(TimeSpan.FromMinutes(1));
        string latest = Fixture(folder, clock);
        var limits = RecordingLimits.Default with { TotalBytes = budget ? (age ? 3400 : 4800) : 100000 };
        string current = Fixture(folder, clock, limits: limits);
        Check(!File.Exists(oldest) && !File.Exists(Path.ChangeExtension(oldest, "hp-session")) &&
            File.Exists(next) == !(age && budget) && File.Exists(latest) && File.Exists(current),
            $"oldest complete sessions removed first (age={age}, budget={budget})");
    }

    private static void CheckProtectedFiles(string folder)
    {
        var clock = new RecordingClock();
        string locked = Fixture(folder, clock);
        string interrupted = Fixture(folder, clock, complete: false);
        string modified = Fixture(folder, clock);
        File.AppendAllText(modified, "unrelated edits");
        string legacy = Path.Combine(folder, "HunterPie-20260101-010101-000-123-1.csv");
        string similar = Path.ChangeExtension(locked, "part000002.csv");
        string export = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Exports")).FullName, Path.GetFileName(locked));
        foreach (string file in new[] { legacy, similar, export })
            File.WriteAllText(file, "preserve");
        string other = Fixture(folder, clock);
        clock.Advance(TimeSpan.FromDays(10));
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Fixture(folder, clock);
            Check(File.Exists(locked) && !File.Exists(other), "locked recording skipped during expiration");
        }
        Fixture(folder, clock);
        Check(!File.Exists(locked) && File.Exists(modified) && File.Exists(interrupted) &&
            File.Exists(Path.ChangeExtension(interrupted, "hp-active")) &&
            new[] { legacy, similar, export }.All(file => File.ReadAllText(file) == "preserve"),
            "unlocked session expires, interrupted, changed, legacy and exported files survive");
    }

    private static readonly RecordingLimits SmallBudget = new(16000, 8000, TimeSpan.FromDays(7));

    private static void ExpectFull(Action write)
    {
        try
        {
            write();
            throw new InvalidOperationException("expected insufficient capacity");
        }
        catch (RecordingFullException) { }
    }

    private static void CheckPressurePlan(string folder, bool feasible)
    {
        var clock = new RecordingClock();
        string first = Fixture(folder, clock, 1200, SmallBudget);
        clock.Advance(TimeSpan.FromMinutes(1));
        string index = Path.ChangeExtension(first, "hp-session");
        if (!feasible)
        {
            string protectedFile = Fixture(folder, clock, 4600, SmallBudget, complete: false);
            ExpectFull(() => Fixture(folder, clock, 3400, SmallBudget));
            Check(File.Exists(first) && File.Exists(index) && File.Exists(protectedFile),
                "impossible pressure request preserves unexpired CSV and index");
            return;
        }

        string second = Fixture(folder, clock, 1200, SmallBudget);
        string active = Fixture(folder, clock, 3000, SmallBudget, complete: false);
        string latest = Fixture(folder, clock, 1200, SmallBudget);
        Check(!File.Exists(first) && !File.Exists(index) && File.Exists(second) &&
            File.Exists(Path.ChangeExtension(second, "hp-session")) && File.Exists(active) && File.Exists(latest),
            "feasible pressure request removes only the oldest necessary session");
    }

    private static void CheckChangedSize(string folder, bool moved)
    {
        var clock = new RecordingClock();
        string original = Fixture(folder, clock, moved ? 6900 : 1200, SmallBudget);
        string index = Path.ChangeExtension(original, "hp-session");
        if (moved)
        {
            string export = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Exports")).FullName,
                Path.GetFileName(original));
            File.Move(original, export);
            string current = Fixture(folder, clock, 1200, SmallBudget);
            Check(File.Exists(index) && File.Exists(current) && new FileInfo(export).Length > 6900,
                "moved CSV leaves only its index charged and export untouched");
            return;
        }

        File.AppendAllText(original, new string('y', 5200));
        long length = new FileInfo(original).Length;
        ExpectFull(() => Fixture(folder, clock, 1200, SmallBudget));
        Check(File.Exists(index) && new FileInfo(original).Length == length &&
            Directory.GetFiles(folder).Sum(f => new FileInfo(f).Length) <= SmallBudget.TotalBytes,
            "grown CSV charged at actual length and protected from deletion");
    }

    private static void CheckLockedPressure(string folder)
    {
        var clock = new RecordingClock();
        string expired = Fixture(folder, clock, 400, SmallBudget);
        clock.Advance(TimeSpan.FromDays(8));
        var keep = SmallBudget with { Retention = TimeSpan.FromDays(30) };
        string eligible = Fixture(folder, clock, 1200, keep);
        clock.Advance(TimeSpan.FromMinutes(1));
        string locked = Fixture(folder, clock, 1200, keep);
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            ExpectFull(() => Fixture(folder, clock, 7000, SmallBudget));

        Check(!File.Exists(expired) && File.Exists(eligible) && File.Exists(locked) &&
            File.Exists(Path.ChangeExtension(eligible, "hp-session")), "expiry independent of insufficient guarded capacity");
        using var released = File.Open(eligible, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static void CheckLockedIndex(string folder)
    {
        var clock = new RecordingClock();
        string first = Fixture(folder, clock);
        string index = Path.ChangeExtension(first, "hp-session");
        var errors = new ConcurrentQueue<string>();
        var log = new PerformanceLog(clock, report: errors.Enqueue, folder: folder);
        using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            StartRecording(log);
            Until(() => log.HasError && !errors.IsEmpty, "locked index warning");
            Check(errors.Count == 1 && log.Status.Contains(Path.GetFileName(index)) &&
                log.Status.Contains("retry", StringComparison.OrdinalIgnoreCase) && !log.IsRecording && File.Exists(first),
                "locked index fails closed with one actionable warning");
        }
        CheckRecovery(log, errors);
    }

    private static void CheckCapacity(string folder)
    {
        var clock = new RecordingClock();
        var limits = RecordingLimits.Default with { TotalBytes = 6100 };
        string id = $"HunterPie-{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        string other = Path.Combine(folder, id + ".csv");
        var live = new RecordingStore(folder, id, clock, limits, File.CreateText);
        using (var writer = live.Open(other))
        {
            writer.WriteLine("utc,game");
            writer.WriteLine(new string('x', 4800));
            var errors = new ConcurrentQueue<string>();
            var log = new PerformanceLog(clock, report: errors.Enqueue, limits: limits, folder: folder);
            StartRecording(log);
            clock.Tick();
            Until(() => log.HasError && !errors.IsEmpty, "insufficient protected capacity");
            Check(!log.IsRecording && log.Completion.IsFaulted && errors.Count == 1 &&
                log.Status.Contains("full") && File.Exists(other), "live reservations stop recording with one warning");
            writer.Flush();
        }
        live.Finish();
        var retry = new PerformanceLog(clock, limits: limits, folder: folder);
        string path = StartRecording(retry);
        StopTwice(retry);
        Check(File.Exists(path) && !File.Exists(other) &&
            Directory.GetFiles(folder).Sum(file => new FileInfo(file).Length) <= limits.TotalBytes,
            "retry evicts closed data and respects the total byte limit");
    }

    private sealed class InterruptedWriter(string file, Action failed) : StreamWriter(file)
    {
        public override void WriteLine(string value)
        {
            if (value.StartsWith("utc,"))
            {
                base.WriteLine(value);
                return;
            }
            base.Write(value[..(value.Length / 2)]);
            base.Flush();
            failed();
            throw new IOException("disk full");
        }
    }

    private static void CheckStorageFailure(string folder, bool denied)
    {
        var clock = new RecordingClock();
        var errors = new ConcurrentQueue<string>();
        bool fail = true;
        int attempts = 0;
        TextWriter Open(string file)
        {
            if (fail && denied)
            {
                attempts++;
                throw new UnauthorizedAccessException("denied");
            }
            if (fail && file.EndsWith(".part000002.csv"))
                return new InterruptedWriter(file, () => attempts++);
            return File.CreateText(file);
        }

        var log = new PerformanceLog(clock, Open, errors.Enqueue,
            RecordingLimits.Default with { SegmentBytes = 100 }, folder);
        string first = StartRecording(log);
        if (!denied)
        {
            log.RecordScan(TimeSpan.FromMilliseconds(12));
            log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
            clock.Tick();
        }
        Until(() => log.HasError && !errors.IsEmpty, "recording storage error");
        Check(attempts == 1 && errors.Count == 1 && !log.IsRecording && log.Completion.IsFaulted &&
            log.Status.Contains(denied ? "denied" : "disk full") &&
            File.Exists(Path.ChangeExtension(first, "hp-active")), "one bounded storage failure, no automatic retries");
        if (!denied)
            Check(File.ReadAllLines(first)[1].Contains(",1,12.000,12.000,"), "prior segment readable after disk failure");
        fail = false;
        clock.Advance(TimeSpan.FromDays(8));
        CheckRecovery(log, errors);
        if (!denied)
        {
            string partial = Path.ChangeExtension(first, "part000002.csv");
            Check(File.Exists(first) && !File.ReadAllText(partial).EndsWith(Environment.NewLine),
                "interrupted row and previous segment preserved past expiration");
        }
    }
}
