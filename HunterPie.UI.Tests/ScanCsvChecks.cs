using HunterPie.UI.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

internal static partial class Program
{
    private static void CheckScanCsv(string folder)
    {
        var clock = new RecordingClock();
        var start = DateTime.UnixEpoch;
        string utc = start.ToString("O");
        const string game = "MonsterHunterWilds";
        string prefix = $"{utc},{game},";
        string[] expected =
        [
            prefix + "Fast,1,0,0,0.125,0.125,0.125,,0",
            prefix + "\"A,\"\"B\"\"\",1,1,1,333.000,333.000,333.000,0,1",
            prefix + "Slow,1,0,0,42.000,42.000,42.000,64,1",
            prefix + "[other],1,1,0,0.250,0.250,0.250,,0",
            prefix + "Again,1,0,0,1.000,1.000,1.000,,0",
            $"{utc},Rise,Changed,1,0,0,1.000,1.000,1.000,,0",
            $"{start.AddSeconds(1):O},Rise,Late,1,0,0,1.000,1.000,1.000,,0",
            $"{start.AddSeconds(1):O},Rise,Later,1,0,0,1.000,1.000,1.000,,0"
        ];

        foreach (int limit in new[] { 235, 4096 })
        {
            string id = $"HunterPie-19700101-000000-000-{Guid.NewGuid():N}";
            var store = new RecordingStore(folder, id, clock, RecordingLimits.Default with { SegmentBytes = limit }, File.CreateText);
            var counters = new PerformanceCounters();
            using (var writer = store.Open(Path.Combine(folder, id + ".scans.csv")))
            {
                writer.WriteLine(ScanCsv.Compact);
                counters.RecordMethod(new("Fast", TimeSpan.FromTicks(1250), null, false, false));
                counters.RecordMethod(new("A,\"B\"", TimeSpan.FromMilliseconds(333), 0, true, true));
                counters.RecordMethod(new("Slow", TimeSpan.FromMilliseconds(42), 64, false, false));
                counters.RecordMethod(new(new string('x', PerformanceCounters.MaxKeyLength + 1), TimeSpan.FromTicks(2500), null, true, false));
                counters.Take(utc, game, writer);
                counters.RecordMethod(new("Again", TimeSpan.FromMilliseconds(1), null, false, false));
                counters.Take(utc, game, writer);
                counters.RecordMethod(new("Changed", TimeSpan.FromMilliseconds(1), null, false, false));
                counters.Take(utc, "Rise", writer);
                counters.RecordMethod(new("Late", TimeSpan.FromMilliseconds(1), null, false, false));
                counters.RecordMethod(new("Later", TimeSpan.FromMilliseconds(1), null, false, false));
                counters.Take(start.AddSeconds(1).ToString("O"), "Rise", writer);
            }
            store.Finish();
            var segments = store.Snapshot().OrderBy(s => s.Number).ToArray();
            var decoded = new List<string>();
            var raw = new List<string>();
            foreach (var segment in segments)
            {
                var lines = File.ReadAllLines(segment.Path);
                var decoder = new ScanCsv(lines[0]);
                Check(lines[0] == ScanCsv.Compact && !lines[1].StartsWith(",") &&
                    new FileInfo(segment.Path).Length <= limit && lines.Length == segment.Rows + 1,
                    "independent compact header, anchor, segment limit and row count");
                raw.AddRange(lines.Skip(1));
                decoded.AddRange(lines.Skip(1).Select(decoder.Expand));
            }
            Check(decoded.SequenceEqual(expected) && raw[1].StartsWith(",,") &&
                raw[4] == expected[4] && raw[5] == expected[5] && raw[6] == expected[6],
                "full scan fixtures match across overflow, escaping, failure, spike, same-time drains and game switch");
            if (limit == 235)
                Check(segments.Length > 1 && raw[2] == expected[2] &&
                    Reassemble(Path.Combine(folder, id + ".csv"), "scans").SequenceEqual(raw),
                    "rotation restores full metadata mid-batch and charges actual bytes");

            string legacy = Path.Combine(folder, "legacy.csv");
            File.WriteAllLines(legacy, new[] { ScanCsv.Legacy }.Concat(expected));
            var incident = new Incident(start, start, game, "Default", 1, false);
            string Export(RecordingStore.Segment[] parts) =>
                Path.Combine(folder, "Exports", incident.Save(folder, start, parts, []));
            var compact = Export(segments);
            var full = Export([new("scans", 1, legacy, expected.Length)]);
            string[] Rows(string path) => File.ReadAllLines(Path.Combine(path, "scans.csv"));
            var manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(compact, "manifest.json")));
            Check(Rows(compact).SequenceEqual(Rows(full)) &&
                Rows(compact).SequenceEqual(new[] { ScanCsv.Legacy }.Concat(expected.Take(6))) &&
                manifest.GetProperty("Rows").GetProperty("scans").GetInt64() == 6 &&
                manifest.GetProperty("FollowUpTruncated").GetBoolean(),
                "partial incident expands legacy-compatible rows before cutoff and counts them once");

            void Reject(string header, params string[] rows)
            {
                File.WriteAllLines(legacy, new[] { header }.Concat(rows));
                try { Export([new("scans", 1, legacy, 2)]); }
                catch (IOException) { return; }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Accepted invalid scan data");
            }
            Reject(ScanCsv.Compact, ",,Missing", expected[0]);
            Reject(ScanCsv.Legacy, expected[0], ",,Legacy");
            Reject(ScanCsv.Compact, expected[0], ",Rise,Missing");
            Reject(ScanCsv.Compact, expected[0], $"{utc},,Missing");
            Reject(ScanCsv.Compact, expected[0]);
            Reject(ScanCsv.Compact, expected[0], ",,Interrupted,1,0,0,2.0");
            Reject(ScanCsv.Compact, expected[0], ",,\"unfinished");
            Check(!Directory.EnumerateDirectories(Path.Combine(folder, "Exports"), "*.partial").Any(),
                "invalid or interrupted scan export leaves no staging directory");
        }
    }
}
