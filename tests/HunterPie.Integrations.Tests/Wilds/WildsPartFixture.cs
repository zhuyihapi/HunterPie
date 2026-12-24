using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using System;
using System.Runtime.InteropServices;

namespace HunterPie.Integrations.Tests;

internal sealed class WildsPartFixture : IDisposable
{
    private readonly nint _buffer = Marshal.AllocHGlobal(32768);
    internal MHWildsMonsterPartData Data;

    internal WildsPartFixture(int regular, int tail)
    {
        if (regular + tail > 64)
            throw new ArgumentOutOfRangeException(nameof(regular));
        Data = new()
        {
            PartsPointer = _buffer,
            BreakablePartsAssociationPointer = _buffer + 1024,
            SeverablePartsPointer = tail == 0 ? 0 : _buffer + 2048,
            SeverablePartsAssociationPointer = tail == 0 ? 0 : _buffer + 3072
        };
        Fill(Data.PartsPointer, Data.BreakablePartsAssociationPointer, 0, regular);
        if (tail > 0)
            Fill(Data.SeverablePartsPointer, Data.SeverablePartsAssociationPointer, regular, tail);
    }

    private void Fill(nint parts, nint breaks, int start, int count)
    {
        Marshal.WriteInt32(parts, 0x1C, count);
        Marshal.WriteInt32(breaks, 0x1C, count);
        for (int i = 0; i < count; i++)
        {
            int id = start + i;
            nint p = _buffer + 4096 + id * 384;
            Marshal.WriteIntPtr(parts, 32 + 8 * i, p);
            Marshal.WriteIntPtr(breaks, 32 + 8 * i, p + 128);
            Marshal.StructureToPtr(new MHWildsPartHealth
            {
                HealthPointer = p + 224, MaxHealthPointer = p + 288, Count = id
            }, p, false);
            Marshal.StructureToPtr(new MHWildsPartBreak
            {
                IsEnabled = true, IsSeverable = start != 0, HealthMultiplier = 2, MaxBreaks = 2, Breaks = id % 2
            }, p + 128, false);
            Marshal.WriteInt64(p, 240, id + 1);
            Marshal.WriteInt64(p, 248, id + 2);
            Marshal.WriteInt64(p, 304, id + 3);
            Marshal.WriteInt64(p, 312, id + 4);
        }
    }

    public void Dispose() => Marshal.FreeHGlobal(_buffer);
}
