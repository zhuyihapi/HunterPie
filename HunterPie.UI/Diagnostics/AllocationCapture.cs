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
    private Channel<string>? _rows;

    internal AllocationSampler? Listener { get { lock (_gate) return _sampler; } }

    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
                return _sampler == null ? TimeSpan.Zero : Duration - clock.GetElapsedTime(_renewed);
        }
    }

    public void StartOrRenew()
    {
        lock (_gate)
        {
            if (_closed)
                return;

            try
            {
                if (_sampler != null && Remaining <= TimeSpan.Zero)
                    End("expired");

                if (_sampler != null)
                {
                    _renewed = clock.GetTimestamp();
                    _expiry!.Change(Duration, Timeout.InfiniteTimeSpan);
                    Mark("renew");
                    return;
                }

                string file = Path.ChangeExtension(path, $"allocations-{++_sequence:D3}.csv");
                var rows = Channel.CreateBounded<string>(8);
                _rows = rows;
                _sampler = new AllocationSampler();
                _sampler.Start();
                _renewed = clock.GetTimestamp();
                _expiry = clock.CreateTimer(Expire, null, Duration, Timeout.InfiniteTimeSpan);
                Scannable.MeasureAllocations = true;
                Mark("start");
                _writers.RemoveAll(t => t.IsCompleted);
                _writers.Add(Task.Run(() => WriteAsync(file, rows)));
            }
            catch (Exception ex)
            {
                Release();
                report(ex.Message);
            }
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
        if (!_rows!.Writer.TryWrite(text))
        {
            Release();
            report("Allocation output fell behind. The capture is incomplete.");
        }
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
            if (_rows != null)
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
        _rows?.Writer.TryComplete();
        _rows = null;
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

    private async Task WriteAsync(string file, Channel<string> rows)
    {
        try
        {
            Directory.CreateDirectory(PerformanceLog.Folder);
            using var writer = open(file);
            writer.WriteLine("utc,game,event,type,samples");
            await foreach (string text in rows.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                writer.Write(text);
                writer.Flush();
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (_rows == rows)
                    Release();
            }
            report($"{Path.GetFileName(file)}: {ex.Message}");
        }
    }
}