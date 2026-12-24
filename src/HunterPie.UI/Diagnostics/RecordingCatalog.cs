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
    private static readonly Regex StreamId = new(@"\A(summary|scans|events|allocations-[0-9]{3,10})\z");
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
            try
            {
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Cannot verify a linked index.");
                var entries = new List<Entry>();
                long charge = Inspect(info, id, entries, out DateTimeOffset? end);
                if (end.HasValue)
                {
                    charge = CurrentSize(info, entries, out bool unchanged);
                    if (unchanged && !File.Exists(Path.ChangeExtension(path, "hp-active")))
                        completed.Add(new(path, end.Value, charge));
                }
                free = checked(free - charge);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Cannot verify recording index {info.Name}. Close any application using it, check access and retry Debug.", ex);
            }
        }

        completed.Sort((a, b) => a.End.CompareTo(b.End));
        using var pressure = new RemovalPlan();
        foreach (var item in completed)
        {
            if (now - item.End >= limits.Retention)
            {
                using var expired = new RemovalPlan();
                if (expired.TryAdd(item))
                    free += expired.Commit();
                continue;
            }

            if (free + pressure.Size >= required)
                break;
            pressure.TryAdd(item);
        }
        // Keep all selected files guarded until we know the entire deficit
        // can be met. A rejected reservation must not cost unexpired history.
        if (free + pressure.Size >= required)
            free += pressure.Commit();
        return free;
    }

    // Recorded sizes authorize deletion. Only bytes still present in this
    // directory count against a closed session's budget.
    private static long CurrentSize(FileInfo index, List<Entry> entries, out bool unchanged)
    {
        long size = index.Length;
        unchanged = true;
        foreach (var entry in entries)
        {
            try
            {
                var attributes = File.GetAttributes(entry.Path);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException($"Ambiguous segment: {entry.Path}");
                var file = new FileInfo(entry.Path);
                long length = file.Length;
                size = checked(size + length);
                unchanged &= length == entry.Size && file.LastWriteTimeUtc.Ticks == entry.Stamp;
            }
            catch (FileNotFoundException)
            {
                // File.Exists also returns false for access errors. Only a
                // confirmed missing segment releases its charge.
                unchanged = false;
            }
        }
        return size;
    }

    private static bool Utc(string value, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
        && time.Offset == TimeSpan.Zero;

    private static long Inspect(FileInfo index, string id, List<Entry> entries, out DateTimeOffset? end)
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
                if (index.Extension == ".hp-active")
                    return reserved;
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
            if (index.Extension == ".hp-session")
            {
                string name = RecordingStore.SegmentName(id, fields[1], number);
                entries.Add(new(Path.Combine(index.DirectoryName!, name), bytes, stamp));
            }
        }

        // No committed footer: retain even after a crash. Reservations include
        // unflushed rows and segments that never received a final index entry.
        return Math.Max(size, reserved);
    }

    private sealed class RemovalPlan : IDisposable
    {
        private readonly List<FileStream> _guards = new();
        public long Size { get; private set; }

        public bool TryAdd(Candidate candidate)
        {
            int first = _guards.Count;
            bool accepted = false;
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
                    _guards.Add(guard);
                    if (guard.Length != entry.Size || File.GetLastWriteTimeUtc(guard.SafeFileHandle).Ticks != entry.Stamp)
                        return false;
                }
                Size += candidate.Size;
                accepted = true;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
            finally
            {
                if (!accepted)
                    ReleaseFrom(first);
            }
        }

        public long Commit()
        {
            foreach (var guard in _guards)
                File.Delete(guard.Name);
            return Size;
        }

        private void ReleaseFrom(int first)
        {
            for (int i = _guards.Count - 1; i >= first; i--)
                _guards[i].Dispose();
            _guards.RemoveRange(first, _guards.Count - first);
        }

        public void Dispose() => ReleaseFrom(0);
    }
}
