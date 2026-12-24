using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;

namespace HunterPie.UI.Diagnostics;

#nullable enable

/// <summary>Process-wide GC allocation ticks, including work after an await.</summary>
internal sealed class AllocationSampler : EventListener
{
    internal const int MaxTypes = 512;
    private readonly object _gate = new();
    private Dictionary<string, long> _samples = new();
    private long _lost;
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
        Record(type);
    }

    internal void Record(string type)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            if (type.Length > PerformanceCounters.MaxKeyLength ||
                (_samples.Count >= MaxTypes && !_samples.ContainsKey(type)))
                _lost++;
            else
                _samples[type] = _samples.GetValueOrDefault(type) + 1;
        }
    }

    public readonly record struct Snapshot(Dictionary<string, long> Samples, long Lost)
    {
        public void Write(string timestamp, string game, TextWriter writer)
        {
            foreach (var (type, count) in Samples)
            {
                string escaped = type.Replace("\"", "\"\"");
                writer.WriteLine($"{timestamp},{game},sample,\"{escaped}\",{count}");
            }
            if (Lost > 0)
                writer.WriteLine($"{timestamp},{game},type_loss,,{Lost}");
        }
    }

    public Snapshot Take()
    {
        lock (_gate)
        {
            var result = new Snapshot(_samples, _lost);
            _samples = new();
            _lost = 0;
            return result;
        }
    }
}
