using HunterPie.TestSupport;
using HunterPie.Core.Tests.Runtime;
using HunterPie.Integrations.Datasources.Common.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Definitions.Monster;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Entity.Enemy;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
[DoNotParallelize]
public class MonsterHealthReadTest
{
    [DataTestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task OnlyCompleteHealthSamplesCanSignalDeath(bool rise, bool capture)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Windows x64 memory reader required");

        await ProductionMappers.EnsureInitializedAsync();
        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        var service = new ScanLifecycleTests.ManualService();
        var catalog = new MonsterNameTests.Catalog();
        nint block = Marshal.AllocHGlobal(0x8000);
        try
        {
            using CommonMonster monster = rise
                ? new MHRMonster(null!, service, block, 7, default, catalog)
                : new MHWMonster(null!, service, block, 7, "test", catalog);
            Task Read() => monster is MHRMonster r
                ? r.ReadHealthAsync(reader, [0], [0])
                : ((MHWMonster)monster).ReadHealthAsync(reader);

            int changes = 0, deaths = 0, captures = 0;
            monster.OnHealthChange += (_, _) => changes++;
            monster.OnDeath += (_, _) => deaths++;
            monster.OnCapture += (_, _) => captures++;
            var lifetime = MonsterLifetime.For(monster);
            nint component = block + 0x100;
            nint pointer = block + (rise ? 0 : 0x7670);
            nint current = rise ? block + 0x200 : component;
            void Sample(float hp)
            {
                Marshal.WriteIntPtr(pointer, component);
                Marshal.WriteIntPtr(component, current);
                Marshal.WriteInt32(component, rise ? 0x18 : 0x60, BitConverter.SingleToInt32Bits(120));
                Marshal.WriteInt32(current, rise ? 0x18 : 0x64, BitConverter.SingleToInt32Bits(hp));
            }

            Marshal.WriteIntPtr(block, 0x310, 0);
            Marshal.WriteIntPtr(pointer, 0);
            await Read();
            Marshal.WriteIntPtr(pointer, 1);
            await Read();
            Assert.AreEqual(-1f, monster.Health);
            Assert.AreEqual(0, changes);
            Assert.IsFalse(lifetime.IsTerminal);

            Sample(100);
            await Read();
            Assert.AreEqual(100f, monster.Health);
            Assert.AreEqual(120f, monster.MaxHealth);
            Marshal.WriteIntPtr(rise ? component : pointer, 1);
            await Read();
            Assert.AreEqual(100f, monster.Health);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(0, deaths);
            Assert.IsFalse(lifetime.IsTerminal);

            Sample(99);
            await Read();
            Assert.AreEqual(99f, monster.Health);
            Assert.AreEqual(2, changes);
            Assert.IsFalse(lifetime.IsTerminal);

            if (capture)
            {
                Marshal.WriteIntPtr(block, 0x310, block + 0x400);
                Marshal.WriteInt32(block, 0x420, (int)MonsterAliveStatus.Dead);
            }
            else
                Sample(0);
            await Read();
            Assert.IsTrue(lifetime.IsTerminal);
            Marshal.WriteIntPtr(block, 0x310, 0);
            Sample(98);
            await Read();
            Assert.IsTrue(lifetime.IsTerminal);
            Assert.AreEqual(capture ? 0 : 1, deaths);
            Assert.AreEqual(capture ? 1 : 0, captures);
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }
    }
}
