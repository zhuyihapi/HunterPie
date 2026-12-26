using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Diagnostics;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;

internal static partial class Program
{
    private static void CheckIncidentRecovery(string folder)
    {
        var clock = new RecordingClock();
        var reports = new ConcurrentQueue<string>();
        var log = new PerformanceLog(clock, path => path.Contains(".allocations-001.")
            ? throw new IOException("optional profile unavailable")
            : File.CreateText(path), reports.Enqueue, folder: folder);
        string exports = Path.Combine(folder, "Exports");
        string source = StartRecording(log);
        log.Profile(true);
        Until(() => !reports.IsEmpty && !log.IsProfiling, "optional profile failure reported");
        try
        {
            log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
            throw new InvalidOperationException("explicit flush missed failed profile");
        }
        catch (IOException ex) when (ex.Message.Contains("optional profile unavailable")) { }

        log.MarkIncident();
        Measurements(new("HealthyScan", TimeSpan.Zero, null, false, false));
        WildsTrace.Current.Enter(new(2));
        clock.Advance(TimeSpan.FromSeconds(29));
        clock.Tick();
        Until(() => log.CanMark, "overlapping failure releases marker");
        string first = Directory.GetDirectories(exports).Single();
        JsonElement Manifest(string path) =>
            JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(path, "manifest.json")));
        Check(Manifest(first).GetProperty("IncompleteStreams").EnumerateArray().Single()
                .GetProperty("Stream").GetString() == "allocations-001" &&
            File.ReadAllText(Path.Combine(first, "scans.csv")).Contains("HealthyScan") &&
            File.ReadAllText(Path.Combine(first, "events.csv")).Contains("Entered"),
            "overlapping failed profile preserves healthy streams");

        log.Profile(true);
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        log.Profile(false);
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        clock.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromMilliseconds(125));
        var mark = clock.GetUtcNow().UtcDateTime;
        log.MarkIncident();
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        clock.Advance(TimeSpan.FromSeconds(29.5));
        log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Measurements(new("LastScan", TimeSpan.Zero, null, false, false));
        WildsTrace.Current.Enter(new(3));
        clock.Advance(TimeSpan.FromMilliseconds(200));
        WildsTrace.Current.Enter(new(4));
        clock.Advance(TimeSpan.FromMilliseconds(800));
        clock.Tick();
        Until(() => log.CanMark, "delayed tick exports after recovery");
        string second = Directory.GetDirectories(exports).Single(p => p != first);
        var manifest = Manifest(second);
        var coverage = manifest.GetProperty("IntervalCoverage");
        StopTwice(log);
        Check(manifest.GetProperty("IncompleteStreams").GetArrayLength() == 0 && reports.Count == 1 &&
            coverage.GetProperty("UncertainTail").GetBoolean() &&
            coverage.GetProperty("CoveredThrough").GetDateTime() == mark.AddSeconds(29.5) &&
            coverage.GetProperty("ExcludedIntervalEnd").GetDateTime() == clock.GetUtcNow().UtcDateTime &&
            coverage.GetProperty("ExcludedScanRows").GetInt64() == 1 &&
            File.ReadAllText(Path.ChangeExtension(source, "scans.csv")).Contains("LastScan") &&
            File.ReadAllLines(Path.Combine(second, "events.csv")).Skip(1).Single().Split(',')[2] == "3",
            "prior failure ages out, delayed scan interval identified, post-window point excluded");
    }

    private static void CheckIncidents(string folder)
    {
        CheckIncidentRecovery(Directory.CreateDirectory(Path.Combine(folder, "recovery")).FullName);
        var clock = new RecordingClock();
        var reports = new ConcurrentQueue<string>();
        var log = new PerformanceLog(clock, folder: folder, report: reports.Enqueue,
            limits: RecordingLimits.Default with { SegmentBytes = 150 });
        string exports = Path.Combine(folder, "Exports");
        log.MarkIncident();
        Check(!log.CanMark && !Directory.Exists(exports), "incidents unavailable outside Debug");
        string idle = log.Status;
        string source = StartRecording(log);
        WildsTrace.Current.Candidate(new(5), 1, WildsReason.MagicUnavailable);
        log.MarkIncident();
        log.MarkIncident();
        Check(!log.CanMark, "overlapping markers do not queue");
        StopTwice(log);
        Until(() => log.Status == idle && log.IncidentStatus.Contains("saved"), "immediate incident saved at Stop");
        string first = Directory.GetDirectories(exports).Single();
        JsonElement Manifest(string path) =>
            JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(path, "manifest.json")));
        CheckSummary(File.ReadAllLines(Path.Combine(first, "summary.csv")), log.TraceOverride);
        var partial = Manifest(first);
        Check(partial.GetProperty("HistoryUnavailable").GetBoolean() &&
            partial.GetProperty("FollowUpTruncated").GetBoolean() &&
            partial.GetProperty("AvailableEnd").GetDateTime() == DateTime.UnixEpoch &&
            File.ReadAllLines(Path.Combine(first, "events.csv")).Last().EndsWith(",Candidate,MagicUnavailable,1") &&
            !clock.Running && !log.CanMark, "both partial boundaries and no delayed recording");

        log.TraceOnStart.Value = true;
        string active = StartRecording(log);
        log.TraceOnStart.Value = false;
        void Sample(string method)
        {
            Measurements(new(method, TimeSpan.FromMilliseconds(2), null, false, false));
            log.FlushAsync().WaitAsync(Watchdog).GetAwaiter().GetResult();
        }
        Sample("Before");
        var stage = new WildsStage(7);
        WildsTrace.Current.Candidate(stage, 1, WildsReason.MagicUnavailable);
        clock.Advance(TimeSpan.FromSeconds(1));
        WildsTrace.Current.Candidate(stage, 1, WildsReason.MagicUnavailable);
        Sample("LeftEdge");
        clock.Advance(TimeSpan.FromMinutes(10));
        log.Profile(true);
        Sources(log).Listener.Record("MarkerType");
        Sources(log).Listener.Record(new string('x', PerformanceCounters.MaxKeyLength + 1));
        log.MarkIncident();
        Sample("Middle");
        log.Profile(false);
        Fixture(folder, clock, limits: RecordingLimits.Default with { Retention = TimeSpan.Zero });
        Check(!File.Exists(source) && File.Exists(active) && File.Exists(Path.Combine(first, "manifest.json")),
            "cleanup during capture preserves active source and independent exports");
        clock.Advance(TimeSpan.FromSeconds(30));
        WildsTrace.Current.Candidate(stage, 1, WildsReason.WrongCategory, 42);
        WildsTrace.Current.Enter(new(7));
        Sample("RightEdge");
        clock.Advance(TimeSpan.FromTicks(1));
        WildsTrace.Current.Candidate(stage, 2, WildsReason.WrongCategory, 43);
        Sample("After");
        clock.Tick();
        Until(() => log.CanMark, "incident export releases marker while recording continues");
        Check(reports.IsEmpty && log.IsRecording, "incident succeeds without stopping Debug");
        string second = Directory.GetDirectories(exports).Single(p => p != first);
        var full = Manifest(second);
        string revision = full.GetProperty("SourceRevision").GetString();
        Check((revision == "local-unknown" || revision.Length == 40 && revision.All(Uri.IsHexDigit)) &&
            Incident.Revision("2.14.0.475+private/path") == "local-unknown" &&
            Incident.Revision("2.14.0.475") == "local-unknown",
            $"incident build {full.GetProperty("Build")} revision {revision}");
        Check(!full.GetProperty("IntervalCoverage").GetProperty("UncertainTail").GetBoolean(),
            "exact endpoint has complete aggregate coverage");
        string[] Rows(string stream) => File.ReadAllLines(Path.Combine(second, stream + ".csv"));
        CheckSummary(Rows("summary"), true);
        Check(Rows("scans").Skip(1).Select(r => r.Split(',')[2]).SequenceEqual(new[] { "LeftEdge", "Middle", "RightEdge" })
            && Rows("summary").Count(r => r.StartsWith("utc,")) == 1 &&
            Rows("events")[0] == EventCsv.Legacy &&
            Rows("events").Skip(1).Select(r => r.Split(',')[7]).SequenceEqual(new[] { "MagicUnavailable", "WrongCategory", "Entered" }) &&
            Rows("events")[1].EndsWith(",2") && Rows("allocations-001").Any(r => r.Contains("MarkerType")),
            "inclusive edges across rotation, one header, ordered scans, Wilds and profiling rows");
        Check(!full.GetProperty("HistoryUnavailable").GetBoolean() && !full.GetProperty("FollowUpTruncated").GetBoolean()
            && full.GetProperty("Losses").GetProperty("type_loss").GetInt64() >= 1
            && full.GetProperty("Profiling").GetBoolean() &&
            full.GetProperty("ProfilingBoundaries").EnumerateArray().Select(e => e.GetProperty("kind").GetString())
                .SequenceEqual(new[] { "start", "disable" }) &&
            !Directory.GetFiles(second).Any(p => File.ReadAllText(p).Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
            "incident options, profiling boundaries and no local profile path");
        StopTwice(log);
        Until(() => log.Status == idle, "finished marked session");

        var denied = Directory.CreateDirectory(Path.Combine(folder, "denied"));
        File.WriteAllText(Path.Combine(denied.FullName, "Exports"), "occupied");
        var failed = new PerformanceLog(clock, folder: denied.FullName, report: reports.Enqueue);
        string original = StartRecording(failed);
        failed.MarkIncident();
        clock.Advance(TimeSpan.FromSeconds(30));
        clock.Tick();
        Until(() => failed.CanMark && !reports.IsEmpty, "failed export releases marker");
        Check(failed.IsRecording && !failed.HasError && failed.IncidentStatus.Contains("failed"),
            "export error leaves recorder usable");
        StopTwice(failed);
        Check(reports.Count == 1 && File.Exists(original), "one incident failure report and intact source");
    }
}
