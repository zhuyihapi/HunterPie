using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class WildsPartScanTests
{
    private sealed class Interrupted(IMemoryBlockReader inner, nint address, bool reorder) : IMemoryBlockReader
    {
        private int _calls;
        public bool TryRead<T>(nint source, Span<T> values) where T : unmanaged
        {
            if (!inner.TryRead(source, values))
                return false;
            if (source != address)
                return true;
            if (!reorder)
                return false;
            if (++_calls == 2)
                values.Reverse();
            return true;
        }
    }

    [TestMethod]
    public async Task PartGroupsStayPairedAndFailuresDoNotPublishPartialUpdates()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds uses Windows x64");
        using var process = Process.GetCurrentProcess();
        var memory = new WindowsMemory(process.Handle);
        using var fixture = new WildsPartFixture(2, 1);
        var data = fixture.Data;
        var samples = (await WildsPartScan.ReadAsync(memory, data))!;
        Assert.AreEqual(3, samples.Length);
        using var part = new MHWildsMonsterPart(new() { String = "part" });
        part.Update(samples[0].ToUpdate(30, 100));
        Assert.AreEqual(130f, part.Health);
        part.Update(samples[1].ToUpdate(20, 100));
        Assert.AreEqual(20f, part.Health);
        Assert.AreEqual(1, part.Count);
        using var tail = new MHWildsMonsterPart(new() { String = "tail" });
        tail.Update(samples[2].ToUpdate(10, 100));
        Assert.AreEqual(400f, tail.MaxSever);
        Assert.AreEqual(10f, tail.Sever);
        nint slots = data.PartsPointer + 32;
        nint first = Marshal.ReadIntPtr(slots);
        Assert.IsNull(await WildsPartScan.ReadAsync(new Interrupted(memory, slots, true), data));
        Assert.IsNull(await WildsPartScan.ReadAsync(new Interrupted(memory, first + 240, false), data));
        Marshal.WriteIntPtr(slots, Marshal.ReadIntPtr(slots + 8));
        Marshal.WriteIntPtr(slots + 8, first);
        var reordered = (await WildsPartScan.ReadAsync(memory, data))!;
        Assert.AreEqual(1, reordered[0].Resets);
        Assert.AreEqual(0, reordered[0].Break.Breaks);
        Marshal.WriteIntPtr(slots + 8, 0);
        Assert.IsNull(await WildsPartScan.ReadAsync(memory, data));
        Marshal.WriteIntPtr(slots + 8, first);
        Marshal.WriteInt32(data.SeverablePartsAssociationPointer, 28, 0);
        Assert.IsNull(await WildsPartScan.ReadAsync(memory, data));
        data.SeverablePartsAssociationPointer = 0;
        Assert.IsNull(await WildsPartScan.ReadAsync(memory, data));
        data.SeverablePartsPointer = 0;
        Assert.AreEqual(2, (await WildsPartScan.ReadAsync(memory, data))!.Length);
        Marshal.WriteInt32(data.PartsPointer, 28, int.MaxValue);
        Assert.IsNull(await WildsPartScan.ReadAsync(memory, data));
        Marshal.WriteInt32(data.PartsPointer, 28, 0);
        Assert.AreEqual(0, (await WildsPartScan.ReadAsync(memory, data))!.Length);
    }
}
