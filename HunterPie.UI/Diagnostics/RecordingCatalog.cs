using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal static class RecordingCatalog
{
    private static readonly Regex SessionId = new(@"\AHunterPie-[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{32}\z");
    private static readonly Regex StreamId = new(@"\A(summary|scans|allocations-[0-9]{3,10})\z");
    private sealed record Candidate(string Index, DateTimeOffset End, long Size);
    private sealed record Entry(string Path, long Size, long Stamp);

    // Called only inside the cross-process catalog mutex. Never glob CSVs or
    // trust an index-provided path. Derive every filename from validated IDs.
    public static long Recover(string folder, string current, DateTimeOffset now, RecordingLimits limits, long required)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("PerformanceLogs must be a local directory, not a link.");

        long free = limits.TotalBytes;
        var completed = new List<Candidate>();
        foreach (string path in Directory.EnumerateFiles(folder, "HunterPie-*.hp-*"))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            if (id == current || !SessionId.IsMatch(id) || ext is not (".hp-session" or ".hp-active"))
                continue;
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            long size = Inspect(info, id, null, out DateTimeOffset? end);
            free = checked(free - size);
            if (end.HasValue && ext == ".hp-session" && !File.Exists(Path.ChangeExtension(path, "hp-active")))
                completed.Add(new(path, end.Value, size));
        }

        completed.Sort((a, b) => a.End.CompareTo(b.End));
        foreach (var item in completed)
        {
            if (now - item.End < limits.Retention && free >= required)
                break;
            if (TryRemove(item))
                free += item.Size;
        }
        return free;
    }

    private static bool Utc(string value, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
        && time.Offset == TimeSpan.Zero;

    private static long Inspect(FileInfo index, string id, List<Entry>? entries, out DateTimeOffset? end)
    {
        end = null;
        using var lines = File.ReadLines(index.FullName).GetEnumerator();
        if (!lines.MoveNext())
            return 0;
        string[] head = lines.Current.Split('|');
        if (head.Length != 3 || head[0] != "HunterPie/1" || head[1] != id || !Utc(head[2], out _))
            return 0;

        long reserved = 0, size = index.Length;
        var sequences = new Dictionary<string, int>();
        while (lines.MoveNext())
        {
            string[] fields = lines.Current.Split('|');
            if (fields is ["R", var amount] && long.TryParse(amount, out long value) && value > reserved)
            {
                reserved = value;
                continue;
            }
            if (fields is ["C", var timestamp, "complete" or "incomplete"] && Utc(timestamp, out var completed) &&
                size <= reserved && !lines.MoveNext())
            {
                end = completed;
                return size;
            }
            if (fields.Length != 7 || fields[0] != "S" || !StreamId.IsMatch(fields[1]) ||
                !int.TryParse(fields[2], out int number) || number != sequences.GetValueOrDefault(fields[1]) + 1 ||
                !Utc(fields[3], out _) || !Utc(fields[4], out _) ||
                !long.TryParse(fields[5], out long bytes) || bytes <= 0 || bytes > long.MaxValue - size ||
                !long.TryParse(fields[6], out long stamp))
                break;

            sequences[fields[1]] = number;
            size += bytes;
            if (entries != null)
            {
                string name = RecordingStore.SegmentName(id, fields[1], number);
                entries.Add(new(Path.Combine(index.DirectoryName!, name), bytes, stamp));
            }
        }

        // No committed footer: retain even after a crash. Reservations include
        // unflushed rows and segments that never received a final index entry.
        return Math.Max(size, reserved);
    }

    private static bool TryRemove(Candidate candidate)
    {
        var guards = new List<FileStream>();
        try
        {
            var index = new FileInfo(candidate.Index);
            var files = new List<Entry>();
            string id = Path.GetFileNameWithoutExtension(index.Name);
            if (Inspect(index, id, files, out var end) != candidate.Size || end != candidate.End)
                return false;
            files.Add(new(index.FullName, index.Length, index.LastWriteTimeUtc.Ticks));

            // Check the entire session before touching any part of it. Even one
            // locked, modified, linked or missing segment protects the session.
            foreach (var entry in files)
            {
                var file = new FileInfo(entry.Path);
                if (!file.Exists || (file.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                    return false;
                // Deny readers and writers through deletion, including between
                // checking the first segment and checking the last.
                var guard = file.Open(FileMode.Open, FileAccess.Read, FileShare.Delete);
                guards.Add(guard);
                if (guard.Length != entry.Size || File.GetLastWriteTimeUtc(guard.SafeFileHandle).Ticks != entry.Stamp)
                    return false;
            }
            foreach (var entry in files)
                File.Delete(entry.Path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            foreach (var guard in guards)
                guard.Dispose();
        }
    }
}
