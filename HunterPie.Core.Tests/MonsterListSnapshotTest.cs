using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class MonsterListSnapshotTest
{
    [TestMethod]
    public async Task FailedPointerHeaderAndPayloadAreDistinctFromAValidEmptyList()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds runs on Windows x64");

        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        nint header = Marshal.AllocHGlobal(64);
        try
        {
            Marshal.WriteIntPtr(header, header);
            Marshal.WriteInt32(header, 8, 1);
            Marshal.WriteIntPtr(header, 0x20, 123);
            CollectionAssert.AreEqual(new nint[] { 123 }, await MonsterListSnapshot.ReadAsync(reader, header));
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, 0));
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(new WindowsMemory(0), header));
            Marshal.WriteIntPtr(header, 1);
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, header));
            Marshal.WriteInt32(header, 8, 701);
            Assert.IsNull(await MonsterListSnapshot.ReadAsync(reader, header));
            Marshal.WriteInt32(header, 8, 0);
            CollectionAssert.AreEqual(Array.Empty<nint>(), await MonsterListSnapshot.ReadAsync(reader, header));
        }
        finally
        {
            Marshal.FreeHGlobal(header);
        }
    }
}
