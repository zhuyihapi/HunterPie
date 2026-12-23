using System;
using System.IO;

namespace HunterPie.UI.Diagnostics;

#nullable enable

internal interface IScanWriter
{
    void WriteScan(string prefix, string payload, bool first);
}

// One decoder per physical segment. Only the two unquoted metadata fields
// need parsing. Preserve the rest of the CSV record verbatim.
internal sealed class ScanCsv
{
    public const string Legacy = "utc,game,method,calls,async_returns,failures,total_ms,avg_ms,max_ms,sync_alloc_bytes,sync_alloc_calls";
    public const string Compact = "utc,game_v2,method,calls,async_returns,failures,total_ms,avg_ms,max_ms,sync_alloc_bytes,sync_alloc_calls";
    private readonly bool _compact;
    private string? _prefix;

    public ScanCsv(string header)
    {
        _compact = header switch
        {
            Legacy => false,
            Compact => true,
            _ => throw new InvalidDataException("Unknown scan CSV version.")
        };
    }

    public string Expand(string row)
    {
        // A rejected row must never leave a usable stale pair behind.
        string? previous = _prefix;
        _prefix = null;
        int first = row.IndexOf(',');
        int second = row.IndexOf(',', first + 1);
        if (first == 0 && second == 1)
        {
            if (!_compact || previous == null)
                throw new InvalidDataException("Scan continuation without a segment-local UTC and game.");
            CheckPayload(row.AsSpan(2));
            _prefix = previous;
            return previous + row[2..];
        }
        if (first <= 0 || second <= first + 1)
            throw new InvalidDataException("Incomplete scan UTC and game pair.");
        CheckPayload(row.AsSpan(second + 1));
        _prefix = row[..(second + 1)];
        return row;
    }

    private static void CheckPayload(ReadOnlySpan<char> payload)
    {
        // Only the method can be quoted. Count separators outside quotes so
        // a torn continuation cannot masquerade as a complete method row.
        bool quoted = false;
        int commas = 0;
        foreach (char c in payload)
        {
            if (c == '"')
                quoted = !quoted;
            else if (!quoted && c == ',')
                commas++;
        }
        if (quoted || commas != 8 || payload[^1] == ',')
            throw new InvalidDataException("Incomplete scan counters.");
    }
}
