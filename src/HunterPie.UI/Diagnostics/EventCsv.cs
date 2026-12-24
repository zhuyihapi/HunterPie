using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using System;
using System.IO;

namespace HunterPie.UI.Diagnostics;

internal static class EventCsv
{
    private const string Columns = ",last_utc,stage,stage_epoch,entity,monster_id,step,reason,count";
    public const string Legacy = "utc" + Columns;
    public const string Compact = "utc_v2" + Columns;
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz-_";

    private static string Encode(long value)
    {
        Span<char> buffer = stackalloc char[11];
        int index = buffer.Length;
        do
        {
            buffer[--index] = Digits[(int)(value & 63)];
            value >>= 6;
        } while (value > 0);
        return new(buffer[index..]);
    }

    private static long Decode(string field)
    {
        if (field.Length is 0 or > 11)
            throw new InvalidDataException("Invalid event field length.");
        long value = 0;
        foreach (char c in field)
        {
            int digit = Digits.IndexOf(c);
            if (digit < 0)
                throw new InvalidDataException("Invalid event digit.");
            value = checked(value * 64 + digit);
        }
        return value;
    }

    // Fall back to the original representation on clock rollback or sentinel IDs.
    public static string Format(WildsRow e)
    {
        if (e.Step != WildsStep.Candidate ||
            e.Reason is not (WildsReason.MagicUnavailable or WildsReason.WrongCategory) ||
            e.Last < e.First || e.Stage < 0 || e.MonsterId < 0 || e.Epoch < 0 || e.Entity < 0 || e.Count <= 0)
            return PerformanceLog.FormatEvent(e);

        string id = e.MonsterId is int known ? Encode(known) : "";
        char reason = e.Reason == WildsReason.MagicUnavailable ? 'M' : 'W';
        return $"@{Encode(e.First.Ticks)},{Encode((e.Last - e.First).Ticks)},{Encode(e.Stage)},{Encode(e.Epoch)},{Encode(e.Entity)},{id},,{reason},{Encode(e.Count)}";
    }

    public static string Expand(string row)
    {
        if (!row.StartsWith('@'))
            return row;
        string[] fields = row[1..].Split(',');
        if (fields.Length != 9 || fields[6] != "" || fields[7] is not ("M" or "W"))
            throw new InvalidDataException("Invalid compact candidate.");
        var first = new DateTime(Decode(fields[0]), DateTimeKind.Utc);
        return PerformanceLog.FormatEvent(new(first, first.AddTicks(Decode(fields[1])),
            checked((int)Decode(fields[2])), Decode(fields[3]), Decode(fields[4]),
            fields[5] == "" ? null : checked((int)Decode(fields[5])), WildsStep.Candidate,
            fields[7] == "M" ? WildsReason.MagicUnavailable : WildsReason.WrongCategory, Decode(fields[8])));
    }
}
