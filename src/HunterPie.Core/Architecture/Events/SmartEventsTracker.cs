using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace HunterPie.Core.Architecture.Events;

// Context construction, its initializers and the scan worker inherit the same
// execution context. Events created elsewhere belong to their own publishers.
public sealed class SmartEventsTracker : IDisposable
{
    private static readonly AsyncLocal<SmartEventsTracker?> Current = new();
    // The debug view may enumerate events, but must not keep publishers alive.
    private static readonly ConditionalWeakTable<ISmartEvent, object> Index = new();
    public static SmartEventsTracker Instance { get; } = new();
    public ISmartEvent[] TrackedEvents => Index.Select(entry => entry.Key).ToArray();

    private SmartEventsTracker() { }

    private readonly SmartEventsTracker? _parent = Current.Value;
    private readonly HashSet<ISmartEvent> _events = new();
    private bool _disposed;

    internal static IDisposable BeginScope() => Current.Value = new SmartEventsTracker();

    internal static SmartEventsTracker? Track(ISmartEvent item)
    {
        Index.Add(item, item);
        SmartEventsTracker? owner = Current.Value;
        if (owner == null)
            return null;

        lock (owner._events)
        {
            if (owner._disposed)
                return null;
            owner._events.Add(item);
            return owner;
        }
    }

    internal static void Untrack(SmartEventsTracker? owner, ISmartEvent item)
    {
        Index.Remove(item);
        if (owner == null)
            return;
        lock (owner._events)
            owner._events.Remove(item);
    }

    public void Dispose()
    {
        ISmartEvent[] events;
        lock (_events)
        {
            if (_disposed)
                return;
            _disposed = true;
            events = [.. _events];
            _events.Clear();
        }
        Current.Value = _parent;
        foreach (ISmartEvent item in events)
            item.Dispose();
    }
}
