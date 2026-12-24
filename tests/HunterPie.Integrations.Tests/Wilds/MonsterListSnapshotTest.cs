using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

[TestClass]
[DoNotParallelize]
public class MonsterListSnapshotTest
{
    [TestMethod]
    public async Task FailedPointerHeaderAndPayloadAreDistinctFromAValidEmptyList()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds runs on Windows x64");

        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        var trace = new WildsTrace(TimeProvider.System);
        var stage = new WildsStage(12);
        nint header = Marshal.AllocHGlobal(64);
        trace.Start();
        try
        {
            Marshal.WriteIntPtr(header, header);
            Marshal.WriteInt32(header, 8, 1);
            Marshal.WriteIntPtr(header, 0x20, 123);
            CollectionAssert.AreEqual(new nint[] { 123 }, await MonsterListSnapshot.ReadAsync(reader, header, stage));
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, 0, stage));
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(new WindowsMemory(0), header, stage));
            Marshal.WriteIntPtr(header, 1);
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, header, stage));
            Marshal.WriteInt32(header, 8, 0);
            CollectionAssert.AreEqual(Array.Empty<nint>(), await MonsterListSnapshot.ReadAsync(reader, header, stage));
            CollectionAssert.AreEqual(new[]
            {
                WildsReason.Entered, WildsReason.Populated, WildsReason.MissingList,
                WildsReason.HeaderUnavailable, WildsReason.PayloadUnavailable, WildsReason.Empty
            }, trace.Take()!.Select(row => row.Reason).ToArray());
        }
        finally
        {
            trace.Stop();
            Marshal.FreeHGlobal(header);
        }
    }

    [TestMethod]
    public async Task ReadableListAccepts700EntriesAndRejects701()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds runs on Windows x64");

        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        var entries = new nint[701];
        entries[699] = 123;
        entries[700] = 456;
        nint header = Marshal.AllocHGlobal(0x20 + entries.Length * IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(header, header);
            Marshal.Copy(entries, 0, header + 0x20, entries.Length);

            Marshal.WriteInt32(header, 8, 700);
            CollectionAssert.AreEqual(entries[..700], await MonsterListSnapshot.ReadAsync(reader, header));

            Marshal.WriteInt32(header, 8, 701);
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, header));
        }
        finally
        {
            Marshal.FreeHGlobal(header);
        }
    }
}
