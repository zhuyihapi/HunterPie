using HunterPie.Core.Client;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal sealed record Incident(DateTime Marked, DateTime Started, string Game, string RenderMode,
    int WpfTier, bool Profiling)
{
    public DateTime End => Marked.AddSeconds(30);
    private DateTime From => Marked.AddMinutes(-10);

    // The UI SDK assembly includes SourceRevisionId even though the entry
    // assembly uses a fixed application version. Never export arbitrary metadata.
    internal static string Revision(string? version)
    {
        string? hash = version?.Split('+') is [_, var suffix] ? suffix : null;
        return hash is { Length: 40 } && hash.All(Uri.IsHexDigit) ? hash : "local-unknown";
    }

    public string Save(string folder, DateTime through, RecordingStore.Segment[] segments,
        AllocationCapture.FailedWindow[] failures)
    {
        var until = through < End ? through : End;
        string name = $"Incident-{Marked:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        string path = Path.Combine(folder, "Exports", name);
        string staging = path + ".partial";
        Directory.CreateDirectory(staging);
        try
        {
            var counts = new Dictionary<string, long>();
            var losses = new Dictionary<string, long>
            {
                ["method_name_losses"] = 0, ["coalesced_ticks"] = 0, ["event_drops"] = 0,
                ["type_loss"] = 0, ["renew_loss"] = 0, ["sample_merge"] = 0
            };
            var boundaries = new List<object>();
            var incomplete = failures.Where(f => f.Start <= until && f.End >= From).ToArray();
            DateTime? lastInterval = null, nextInterval = null;
            long excludedScanRows = 0;
            foreach (var group in segments.GroupBy(s => s.Stream).OrderByDescending(g => g.Key == "summary"))
            {
                string stream = group.Key;
                if (failures.Any(f => f.Stream == stream))
                    continue;
                string file = Path.Combine(staging, stream + ".csv");
                using var output = new StreamWriter(file);
                DateTime? activeSince = null;
                string? header = null;
                counts[stream] = 0;
                foreach (var segment in group.OrderBy(s => s.Number))
                {
                    using var input = new StreamReader(new FileStream(segment.Path, FileMode.Open,
                        FileAccess.Read, FileShare.ReadWrite));
                    string columns = input.ReadLine() ?? throw new EndOfStreamException();
                    var scans = stream == "scans" ? new ScanCsv(columns) : null;
                    if (scans != null)
                        columns = ScanCsv.Legacy;
                    bool compactEvents = stream == "events" && columns == EventCsv.Compact;
                    if (compactEvents)
                        columns = EventCsv.Legacy;
                    if (header == null)
                        output.WriteLine(header = columns);
                    else if (header != columns)
                        throw new InvalidDataException("Inconsistent recording headers.");

                    for (long i = 0; i < segment.Rows; i++)
                    {
                        string row = ReadRecord(input);
                        if (scans != null)
                            row = scans.Expand(row);
                        if (compactEvents)
                            row = EventCsv.Expand(row);
                        int comma = row.IndexOf(',');
                        DateTime utc = Parse(row[..comma]);
                        // Scans share the summary drain timestamp. Keep the CSV
                        // cutoff strict even if the worker drained a mixed interval.
                        if (utc > until)
                        {
                            if (stream == "summary")
                                nextInterval ??= utc;
                            if (stream == "scans" && utc == nextInterval && lastInterval != until)
                                excludedScanRows++;
                            continue;
                        }
                        if (stream == "summary")
                            lastInterval = utc;
                        if (stream.StartsWith("allocations-", StringComparison.Ordinal))
                        {
                            // Only the fourth column (type) can contain quoted commas.
                            string kind = row.Split(',', 4)[2];
                            if (utc < From)
                            {
                                if (kind == "start")
                                    activeSince = utc;
                                if (kind is "disable" or "expired" or "stop")
                                    activeSince = null;
                                continue;
                            }
                            if (activeSince is { } start)
                            {
                                boundaries.Add(new { stream, utc = From, kind = "active_at_start", started = start });
                                activeSince = null;
                            }
                            if (kind is "start" or "renew" or "disable" or "expired" or "stop")
                                boundaries.Add(new { stream, utc, kind });
                            if (kind is "type_loss" or "renew_loss" or "sample_merge")
                                losses[kind] += Number(row[(row.LastIndexOf(',') + 1)..]);
                        }
                        if (stream == "events")
                        {
                            var fields = row.Split(',');
                            if (Parse(fields[1]) < From)
                                continue;
                            if (fields[6] == "Loss")
                                losses["event_drops"] += Number(fields[8]);
                        }
                        else if (utc < From)
                            continue;

                        if (stream == "summary")
                        {
                            var fields = row.Split(',');
                            losses["method_name_losses"] += Number(fields[^2]);
                            losses["coalesced_ticks"] += Number(fields[^1]);
                        }
                        output.WriteLine(row);
                        counts[stream]++;
                    }
                }
                if (counts[stream] == 0 && stream.StartsWith("allocations-", StringComparison.Ordinal))
                {
                    output.Close();
                    File.Delete(file);
                    counts.Remove(stream);
                }
            }
            var manifest = new
            {
                Build = ClientInfo.Version.ToString(),
                SourceRevision = Revision(typeof(Incident).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion),
                Game, RenderMode, WpfTier, Debug = true, Profiling, Marked,
                IncompleteStreams = incomplete,
                IntervalCoverage = new
                {
                    Streams = new[] { "summary", "scans" },
                    CoveredThrough = lastInterval,
                    UncertainTail = lastInterval != until,
                    ExcludedIntervalEnd = lastInterval == until ? null : nextInterval,
                    ExcludedScanRows = excludedScanRows
                },
                RequestedStart = From, RequestedEnd = End, RecordingStart = Started,
                AvailableStart = Started > From ? Started : From, AvailableEnd = until,
                HistoryUnavailable = Started > From, FollowUpTruncated = until < End,
                Rows = counts, Losses = losses, ProfilingBoundaries = boundaries
            };
            File.WriteAllText(Path.Combine(staging, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            Directory.Move(staging, path);
            return name;
        }
        catch
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static DateTime Parse(string utc) =>
        DateTime.ParseExact(utc, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static long Number(string value) => long.Parse(value, CultureInfo.InvariantCulture);

    // Scanner names and allocation types can contain escaped quotes and newlines.
    private static string ReadRecord(StreamReader input)
    {
        string row = input.ReadLine() ?? throw new EndOfStreamException();
        while (row.Count(c => c == '"') % 2 != 0)
            row += Environment.NewLine + (input.ReadLine() ?? throw new EndOfStreamException());
        return row;
    }
}
