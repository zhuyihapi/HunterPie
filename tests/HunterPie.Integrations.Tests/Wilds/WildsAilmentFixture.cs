using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using System;
using System.Runtime.InteropServices;

namespace HunterPie.Integrations.Tests;

internal sealed class WildsAilmentFixture : IDisposable
{
    internal readonly nint Array = Marshal.AllocHGlobal(16384);
    internal nint Slot(int index) => Array + 512 + index * 384;

    internal WildsAilmentFixture(int count)
    {
        if (count < 0 || count > 32)
            throw new ArgumentOutOfRangeException(nameof(count));
        Marshal.WriteInt32(Array, 28, count);
        for (int i = 0; i < count; i++)
            Set(i, i);
    }

    internal void Set(int index, int id, int active = 1, bool buildup = true)
    {
        nint slot = Slot(index);
        Marshal.WriteIntPtr(Array, 32 + index * 8, slot);
        Marshal.StructureToPtr(new MHWildsAilment
        {
            Id = id, IsActive = active, Timer = new() { Current = id, Max = 60 },
            BuildUpPointer = buildup ? slot + 256 : 0
        }, slot, false);
        Marshal.StructureToPtr(new MHWildsBuildUp { Current = id + 1, Max = 100 }, slot + 256, false);
    }

    public void Dispose() => Marshal.FreeHGlobal(Array);
}
