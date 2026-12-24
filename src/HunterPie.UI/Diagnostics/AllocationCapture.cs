using HunterPie.Core.Domain;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace HunterPie.UI.Diagnostics;

#nullable enable

// One controller per Debug session. Timer callbacks never need the dispatcher
// or the disk worker to detach the process-wide listener.
internal sealed class AllocationCapture(TimeProvider clock, Func<string> game,
    string path, Func<string, TextWriter> open, Action<string> report)
{
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(30);
    private readonly object _gate = new();
    private readonly List<Task<IOException?>> _writers = new();
    private AllocationSampler? _sampler;
    private ITimer? _expiry;
    private long _renewed;
    private int _sequence;
    private bool _closed;
    internal const int MaxWriters = 3;
    private Window? _window;
    private readonly record struct Batch(DateTime Utc, string Game, string? Transition,
        AllocationSampler.Snapshot? Samples, long Merged, long MissedRenewals, bool Flush, TaskCompletionSource? Ack);

    internal sealed record FailedWindow(string Stream, DateTime Start, DateTime End);
    internal sealed class ProfileException(string message) : IOException(message);
    private readonly List<FailedWindow> _failures = new();

    internal FailedWindow[] FailedWindows()
    {
        lock (_gate)
            return _failures.ToArray();
    }

    private sealed class Window(string file, string stream, DateTime start)
    {
        public string File { get; } = file;
        public string Stream { get; } = stream;
        public DateTime Start { get; } = start;
        public DateTime? End;
        public Channel<Batch> Rows { get; } = Channel.CreateBounded<Batch>(8);
        public long Merged, MissedRenewals;
        public TaskCompletionSource? PendingFlush;
        public Task<IOException?> Writer = Task.FromResult<IOException?>(null);
        public IOException? Error;
    }

    public string? LastError { get; private set; }

    // Called under _gate. A full queue and a later disk error can affect the same file.
    private void Fail(Window window, string reason)
    {
        if (window.Error != null)
            return;
        _failures.Add(new(window.Stream, window.Start, window.End ?? clock.GetUtcNow().UtcDateTime));
        window.Error = new ProfileException($"{Path.GetFileName(window.File)}: {reason}");
        window.PendingFlush?.TrySetException(window.Error);
        if (_window == window)
            Release();
        LastError = $"Allocation capture failed. {window.Error.Message}";
        report(LastError);
    }

    internal AllocationSampler? Listener { get { lock (_gate) return _sampler; } }

    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
                return _sampler == null ? TimeSpan.Zero : Duration - clock.GetElapsedTime(_renewed);
        }
    }

    public bool StartOrRenew()
    {
        lock (_gate)
        {
            if (_closed)
                return false;

            try
            {
                if (_sampler != null && Remaining <= TimeSpan.Zero)
                    End("expired");

                if (_sampler != null)
                {
                    _renewed = clock.GetTimestamp();
                    _expiry!.Change(Duration, Timeout.InfiniteTimeSpan);
                    Mark("renew");
                    return true;
                }

                // End only closes the channel. The previous file may still be blocked in I/O.
                _writers.RemoveAll(t => t.IsCompleted);
                if (_writers.Count >= MaxWriters)
                    return false;

                string stream = $"allocations-{++_sequence:D3}";
                var window = new Window(Path.ChangeExtension(path, stream + ".csv"), stream, clock.GetUtcNow().UtcDateTime);
                _window = window;
                _sampler = new AllocationSampler();
                _sampler.Start();
                _renewed = clock.GetTimestamp();
                _expiry = clock.CreateTimer(Expire, null, Duration, Timeout.InfiniteTimeSpan);
                Scannable.MeasureAllocations = true;
                Mark("start");
                window.Writer = Task.Run(() => WriteAsync(window));
                _writers.Add(window.Writer);
            }
            catch (Exception ex) when (_window != null)
            {
                Fail(_window, ex.Message);
            }
            return true;
        }
    }

    private void Expire(object? state)
    {
        lock (_gate)
        {
            // A callback may already have been queued when the user renewed.
            if (_sampler == null)
                return;
            TimeSpan remaining = Remaining;
            if (remaining <= TimeSpan.Zero)
                End("expired");
            else
                _expiry!.Change(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
        }
    }

    // One producer at a time under _gate. Leave room for renewals, a forced
    // flush and the terminal boundary, even if the file cannot be opened yet.
    private void Mark(string kind)
    {
        if (kind == "renew" && _window!.Rows.Reader.Count >= 6)
        {
            _window.MissedRenewals++;
            return;
        }
        Enqueue(kind, true);
    }

    private void Enqueue(string? transition, bool flush, TaskCompletionSource? ack = null)
    {
        Window window = _window!;
        var batch = new Batch(clock.GetUtcNow().UtcDateTime, game(), transition,
            transition == "start" ? null : _sampler!.Take(), window.Merged, window.MissedRenewals, flush, ack);
        window.Merged = window.MissedRenewals = 0;
        if (!window.Rows.Writer.TryWrite(batch))
            Fail(window, "Allocation output fell behind. The capture is incomplete.");
    }

    public Task Collect(bool flush, bool force)
    {
        lock (_gate)
        {
            if (!force)
            {
                // Retain counts in the bounded live table under backpressure.
                if (_window != null)
                {
                    if (_window.Rows.Reader.Count < 4)
                        Enqueue(null, flush);
                    else
                        _window.Merged++;
                }
                return Task.CompletedTask;
            }

            var pending = new List<Task>(MaxWriters);
            foreach (var writer in _writers)
                if (writer != _window?.Writer)
                    pending.Add(RequireCompleteFileAsync(writer));
            if (_window is { } window)
            {
                var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.PendingFlush = ack;
                pending.Add(ack.Task);
                Enqueue(null, true, ack);
            }
            return Task.WhenAll(pending);
        }
    }

    public void End(string reason)
    {
        lock (_gate)
        {
            if (_sampler == null)
                return;

            _window!.End = clock.GetUtcNow().UtcDateTime;
            _sampler.Freeze();
            Scannable.MeasureAllocations = false;
            Mark(reason);
            Release();
        }
    }

    private void Release()
    {
        _expiry?.Dispose();
        _expiry = null;
        _sampler?.Dispose();
        _sampler = null;
        Scannable.MeasureAllocations = false;
        _window?.Rows.Writer.TryComplete();
        _window = null;
    }

    public Task Close()
    {
        lock (_gate)
        {
            _closed = true;
            End("stop");
            return Task.WhenAll(_writers);
        }
    }

    // Close waits for resource release without faulting ordinary Debug. Only
    // an explicit flush requires the draining file to have succeeded.
    private static async Task RequireCompleteFileAsync(Task<IOException?> writer)
    {
        if (await writer.ConfigureAwait(false) is { } error)
            throw error;
    }

    private async Task<IOException?> WriteAsync(Window window)
    {
        try
        {
            using var writer = open(window.File);
            writer.WriteLine("utc,game,event,type,samples");
            await foreach (Batch batch in window.Rows.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                string utc = batch.Utc.ToString("O");
                batch.Samples?.Write(utc, batch.Game, writer);
                if (batch.Merged > 0)
                    writer.WriteLine($"{utc},{batch.Game},sample_merge,,{batch.Merged}");
                if (batch.MissedRenewals > 0)
                    writer.WriteLine($"{utc},{batch.Game},renew_loss,,{batch.MissedRenewals}");
                if (batch.Transition != null)
                    writer.Write($"{utc},{batch.Game},{batch.Transition},,{Environment.NewLine}");
                if (batch.Flush)
                    writer.Flush();
                batch.Ack?.TrySetResult();
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (ex is RecordingStoreException failure)
                {
                    // The shared store wakes the main writer to report this once.
                    window.Error = failure;
                    window.PendingFlush?.TrySetException(ex);
                    if (_window == window)
                        Release();
                }
                else
                    Fail(window, ex.Message);
            }
        }
        return window.Error;
    }
}
