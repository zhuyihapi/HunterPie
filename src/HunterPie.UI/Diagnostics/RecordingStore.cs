using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal sealed record RecordingLimits(long SegmentBytes, long TotalBytes, TimeSpan Retention)
{
    public static RecordingLimits Default { get; } = new(16L << 20, 256L << 20, TimeSpan.FromDays(7));
}

internal class RecordingStoreException(string message, Exception? cause = null) : IOException(message, cause);

internal sealed class RecordingFullException() : RecordingStoreException(
    "PerformanceLogs is full. No more completed recordings can be removed safely. Free space and retry Debug.");

// Only writer threads enter this store. Reserve bytes before buffering rows so
// other HunterPie processes also account for data that has not reached disk.
internal sealed class RecordingStore(string folder, string id, TimeProvider clock, RecordingLimits limits,
    Func<string, TextWriter> open)
{
    private readonly object _gate = new();
    private readonly string _journal = Path.Combine(folder, id + ".hp-active");
    // These include delimiters and line endings for the fixed-width IDs and
    // UTC fields. Reserve the close records before accepting any CSV data.
    private const int RecordAllowance = 256;
    private const int ReservationAllowance = 32;
    private long _reserved, _used;
    private bool _interrupted;
    private volatile RecordingStoreException? _failure;
    public Action? WakeOnFailure { private get; set; }
    public void CheckCapacity()
    {
        if (_failure != null)
            throw _failure;
    }

    public TextWriter Open(string path)
    {
        string suffix = Path.GetFileNameWithoutExtension(path)[id.Length..];
        string stream = suffix.Length == 0 ? "summary" : suffix[1..];
        return new SegmentWriter(this, stream, limits.SegmentBytes);
    }

    // Only expose complete, flushed records from writers owned by this session.
    internal sealed record Segment(string Stream, int Number, string Path, long Rows);
    private readonly Dictionary<(string, int), Segment> _segments = new();

    private void CommitRows(string stream, int number, long rows)
    {
        lock (_gate)
            _segments[(stream, number)] = new(stream, number, PathFor(stream, number), rows);
    }

    public Segment[] Snapshot()
    {
        lock (_gate)
            return _segments.Values.ToArray();
    }

    private string PathFor(string stream, int number) =>
        Path.Combine(folder, SegmentName(id, stream, number));

    internal static string SegmentName(string session, string stream, int number)
    {
        string suffix = stream == "summary" ? "" : "." + stream;
        return session + suffix + (number == 1 ? "" : $".part{number:D6}") + ".csv";
    }

    private void Charge(long bytes)
    {
        lock (_gate)
        {
            CheckCapacity();
            try
            {
                if (_used + bytes > _reserved)
                {
                    Directory.CreateDirectory(folder);
                    using var lease = new CatalogLock();
                    long required = _used + bytes + ReservationAllowance;
                    if (_reserved == 0)
                        required += RecordAllowance; // start and end records
                    long available = RecordingCatalog.Recover(folder, id, clock.GetUtcNow(), limits, required);
                    if (available < required)
                        throw new RecordingFullException();

                    if (_reserved == 0)
                    {
                        using var header = new StreamWriter(new FileStream(_journal, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                        header.WriteLine($"HunterPie/1|{id}|{clock.GetUtcNow():O}");
                        _used += RecordAllowance;
                    }

                    // Do not evict another session just to round up a reservation.
                    long target = Math.Min(available, required + Math.Min(65536, limits.TotalBytes / 128));
                    File.AppendAllText(_journal, $"R|{target}\n");
                    _reserved = target;
                    _used += ReservationAllowance;
                }
                _used += bytes;
            }
            catch (Exception ex)
            {
                _failure = ex as RecordingStoreException ?? new RecordingStoreException(ex.Message, ex);
                WakeOnFailure?.Invoke();
                throw _failure;
            }
        }
    }

    private void Closed(string stream, int number, DateTimeOffset start, long size)
    {
        lock (_gate)
        {
            var info = new FileInfo(PathFor(stream, number));
            if (info.Length != size)
                throw new IOException($"Unexpected segment size: {info.Name}");
            using var lease = new CatalogLock();
            File.AppendAllText(_journal, $"S|{stream}|{number}|{start:O}|{clock.GetUtcNow():O}|{size}|{info.LastWriteTimeUtc.Ticks}\n");
        }
    }

    public void Finish(bool complete = true)
    {
        lock (_gate)
        {
            if (_interrupted || _reserved == 0)
                return;
            using var lease = new CatalogLock();
            string status = complete && _failure == null ? "complete" : "incomplete";
            File.AppendAllText(_journal, $"C|{clock.GetUtcNow():O}|{status}\n");
            File.Move(_journal, Path.Combine(folder, id + ".hp-session"));
        }
    }

    // All stores use the same short catalog transaction. No CSV writes,
    // dispatcher callbacks or asynchronous waits while holding the mutex.
    private sealed class CatalogLock : IDisposable
    {
        private readonly Mutex _mutex = new(false, @"Global\HunterPie.RecordingCatalog.v1");

        public CatalogLock()
        {
            try
            {
                if (!_mutex.WaitOne(TimeSpan.FromSeconds(2)))
                {
                    _mutex.Dispose();
                    throw new IOException("PerformanceLogs catalog is busy.");
                }
            }
            catch (AbandonedMutexException)
            {
                // The abandoned owner's active journal remains protected.
            }
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }

    private sealed class SegmentWriter(RecordingStore store, string stream, long limit) : TextWriter, IScanWriter
    {
        private TextWriter? _file;
        private string? _header;
        private int _number;
        private long _bytes, _rows;
        private bool _hasData, _damaged;
        private DateTimeOffset _start;
        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => Append(value ?? "", true);
        public override void Write(string? value) => Append(value ?? "", false);

        public void WriteScan(string prefix, string payload, bool first)
        {
            if (first || !_hasData)
                Append(prefix + payload, true);
            else
                Append(",," + payload, true, prefix);
        }

        private void Append(string value, bool line, string? restorePrefix = null)
        {
            long size = Encoding.GetByteCount(value) + (line ? Encoding.GetByteCount(NewLine) : 0);
            if (_header == null)
            {
                _header = value;
                Start();
                return;
            }

            // A single oversized record owns its segment. Never split a CSV row.
            if (_hasData && _bytes + size > limit)
            {
                CloseSegment();
                Start();
                if (restorePrefix != null)
                {
                    value = restorePrefix + value[2..];
                    size = Encoding.GetByteCount(value) + Encoding.GetByteCount(NewLine);
                }
            }
            store.Charge(size);
            try
            {
                if (line)
                    _file!.WriteLine(value);
                else
                    _file!.Write(value);
                _bytes += size;
                _rows++;
                _hasData = true;
            }
            catch
            {
                _damaged = true;
                store.Interrupt();
                throw;
            }
        }

        private void Start()
        {
            _bytes = Encoding.GetByteCount(_header!) + Encoding.GetByteCount(NewLine);
            store.Charge(_bytes + RecordAllowance);
            _start = store.Now;
            _hasData = false;
            _rows = 0;
            try
            {
                _file = store.Create(store.PathFor(stream, ++_number));
                _file.WriteLine(_header);
            }
            catch
            {
                _damaged = true;
                store.Interrupt();
                throw;
            }
        }

        public override void Flush()
        {
            try
            {
                if (_file != null)
                {
                    _file.Flush();
                    store.CommitRows(stream, _number, _rows);
                }
            }
            catch
            {
                _damaged = true;
                store.Interrupt();
                throw;
            }
        }

        private void CloseSegment()
        {
            if (_file is not { } file)
                return;
            _file = null;
            try
            {
                using (file)
                {
                    if (!_damaged)
                    {
                        file.Flush();
                        store.CommitRows(stream, _number, _rows);
                    }
                }
                if (!_damaged)
                    store.Closed(stream, _number, _start, _bytes);
            }
            catch
            {
                _damaged = true;
                store.Interrupt();
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                CloseSegment();
            base.Dispose(disposing);
        }
    }

    private DateTimeOffset Now => clock.GetUtcNow();
    private TextWriter Create(string file) => open(file);
    private void Interrupt() { lock (_gate) _interrupted = true; }
}
