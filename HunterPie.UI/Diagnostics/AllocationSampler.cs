using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;

namespace HunterPie.UI.Diagnostics;

#nullable enable

/// <summary>Process-wide GC allocation ticks, including work after an await.</summary>
internal sealed class AllocationSampler : EventListener
{
    private readonly Dictionary<string, int> _samples = new();
    private volatile bool _stopped;

    // End the event subscription immediately. The writer can still drain the
    // buffered counts after the listener has been detached.
    public void Freeze() => _stopped = true;

    public override void Dispose()
    {
        _stopped = true;
        base.Dispose();
    }

    // Subscribe after construction so the owner can dispose us if enabling fails.
    // EventSourceCreated also enumerates sources that already exist.
    public void Start()
    {
        EventSourceCreated += (_, args) =>
        {
            if (!_stopped && args.EventSource.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(args.EventSource, EventLevel.Verbose, (EventKeywords)1); // GC keyword
        };
    }

    protected override void OnEventWritten(EventWrittenEventArgs args)
    {
        if (args.EventId != 10 || _stopped || args.PayloadNames == null || args.Payload == null)
            return;

        int index = args.PayloadNames.IndexOf("TypeName");
        if (index < 0 || args.Payload[index] is not string type)
            return;

        // Never keep object addresses or event payloads. A tick is not an exact byte count.
        lock (_samples)
            if (!_stopped)
                _samples[type] = _samples.GetValueOrDefault(type) + 1;
    }

    public void Take(string timestamp, string game, TextWriter buffer)
    {
        lock (_samples)
        {
            foreach (var (type, count) in _samples)
            {
                string escaped = type.Replace("\"", "\"\"");
                buffer.WriteLine($"{timestamp},{game},sample,\"{escaped}\",{count}");
            }
            _samples.Clear();
        }
    }
}
