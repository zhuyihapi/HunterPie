using System;
using System.Threading;

namespace HunterPie.Core.Client;

// One reusable timer per registered file. Explicit saves invalidate queued callbacks.
internal sealed class DeferredSave : IDisposable
{
    private readonly Action _write;
    private readonly Timer _timer;
    private readonly object _gate;
    private SynchronizationContext? _context;
    private long _due;
    private bool _pending;

    public DeferredSave(Action write, object gate)
    {
        _gate = gate;
        _write = write;
        _timer = new Timer(OnTimer);
    }

    public bool Pending { get { lock (_gate) return _pending; } }

    public void Request()
    {
        lock (_gate)
        {
            _pending = true;
            _context = SynchronizationContext.Current;
            _due = Environment.TickCount64 + 500;
            _timer.Change(500, Timeout.Infinite);
        }
    }

    private void OnTimer(object? state)
    {
        SynchronizationContext? context;
        lock (_gate)
            context = _context;

        if (context == null)
            SaveIfDue();
        else
            context.Post(_ => SaveIfDue(), null);
    }

    private void SaveIfDue()
    {
        lock (_gate)
        {
            if (!_pending)
                return;

            long remaining = _due - Environment.TickCount64;
            if (remaining > 0)
            {
                _timer.Change((int)remaining, Timeout.Infinite);
                return;
            }
            SaveNow();
        }
    }

    public void SaveNow()
    {
        lock (_gate)
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _pending = false;
            _context = null;
            _write();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _pending = false;
            _timer.Dispose();
        }
    }
}
