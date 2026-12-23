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
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(10);
    private readonly object _gate = new();
    private readonly List<Task> _writers = new();
    private AllocationSampler? _sampler;
    private ITimer? _expiry;
    private long _renewed;
    private int _sequence;
    private bool _closed;
    internal const int MaxWriters = 3;
    private Window? _window;
    private sealed class Window(string file)
    {
        public string File { get; } = file;
        public Channel<string> Rows { get; } = Channel.CreateBounded<string>(8);
        public bool Failed { get; set; }
    }

    public string? LastError { get; private set; }

    // Called under _gate. A full queue and a later disk error can affect the same file.
    private void Fail(Window window, string reason)
    {
        if (window.Failed)
            return;
        window.Failed = true;
        if (_window == window)
            Release();
        LastError = $"Allocation capture failed. {Path.GetFileName(window.File)}: {reason}";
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

                var window = new Window(Path.ChangeExtension(path, $"allocations-{++_sequence:D3}.csv"));
                _window = window;
                _sampler = new AllocationSampler();
                _sampler.Start();
                _renewed = clock.GetTimestamp();
                _expiry = clock.CreateTimer(Expire, null, Duration, Timeout.InfiniteTimeSpan);
                Scannable.MeasureAllocations = true;
                Mark("start");
                _writers.Add(Task.Run(() => WriteAsync(window)));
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

    private void Mark(string kind) =>
        Enqueue($"{clock.GetUtcNow().UtcDateTime:O},{game()},{kind},,{Environment.NewLine}");

    private void Enqueue(string text)
    {
        if (!_window!.Rows.Writer.TryWrite(text))
            Fail(_window, "Allocation output fell behind. The capture is incomplete.");
    }

    public void Collect()
    {
        lock (_gate)
        {
            if (_sampler == null)
                return;

            using var buffer = new StringWriter();
            _sampler.Take(clock.GetUtcNow().UtcDateTime.ToString("O"), game(), buffer);
            if (buffer.GetStringBuilder().Length > 0)
                Enqueue(buffer.ToString());
        }
    }

    public void End(string reason)
    {
        lock (_gate)
        {
            if (_sampler == null)
                return;

            _sampler.Freeze();
            Scannable.MeasureAllocations = false;
            Collect();
            if (_window != null)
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

    private async Task WriteAsync(Window window)
    {
        try
        {
            Directory.CreateDirectory(PerformanceLog.Folder);
            using var writer = open(window.File);
            writer.WriteLine("utc,game,event,type,samples");
            await foreach (string text in window.Rows.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                writer.Write(text);
                writer.Flush();
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
                Fail(window, ex.Message);
        }
    }
}
