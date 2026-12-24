using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class WildsAilmentScanTests
{
    private sealed class Changed(IMemoryBlockReader inner, nint slots) : IMemoryBlockReader
    {
        private int _reads;
        public bool TryRead<T>(nint address, Span<T> result) where T : unmanaged
        {
            if (!inner.TryRead(address, result))
                return false;
            if (address == slots && ++_reads == 2)
                result.Reverse();
            return true;
        }
    }

    [TestMethod]
    public async Task StatusIdentityAndExpirySurviveUnknownReorderedAndPartialReads()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds uses Windows x64");
        using var process = Process.GetCurrentProcess();
        var memory = new WindowsMemory(process.Handle);
        using var fixture = new WildsAilmentFixture(3);
        var entities = new List<MHWildsMonsterAilment>();
        int found = 0;
        Task Scan() => WildsAilmentScan.ReadAsync(memory, fixture.Array,
            (samples, complete) => WildsAilmentScan.Apply(entities, samples, complete,
                id => id == 1 ? null : new() { Id = id, String = $"status{id}" }, _ => found++));

        await Scan();
        var first = entities[0];
        var last = entities[1];
        Assert.AreEqual(2, found);
        Assert.AreEqual(3f, last.BuildUp);
        fixture.Set(0, 2, active: 0);
        fixture.Set(2, 0);
        await Scan();
        Assert.AreEqual(0f, last.Timer);
        Assert.AreEqual(60f, first.Timer);
        Assert.AreEqual(1, first.Counter);
        fixture.Set(0, 2);
        Marshal.WriteIntPtr(fixture.Slot(0), 32, 1);
        Marshal.WriteIntPtr(fixture.Array, 48, 0);
        await Scan();
        Assert.AreEqual(60f, first.Timer);
        Assert.AreEqual(58f, last.Timer);
        Assert.AreEqual(2, last.Counter);
        Assert.AreEqual(3f, last.BuildUp);

        fixture.Set(0, 2, buildup: false);
        Marshal.WriteInt32(fixture.Array, 28, 1);
        await Scan();
        Assert.AreEqual(0f, first.Timer);
        Assert.AreEqual(0f, first.BuildUp);
        Assert.AreEqual(0f, last.BuildUp);
        Marshal.WriteInt32(fixture.Array, 28, 0);
        await Scan();
        Assert.AreEqual(0f, last.Timer);
        Assert.AreEqual(2, found);

        using var large = new WildsAilmentFixture(31);
        bool published = false;
        await WildsAilmentScan.ReadAsync(new Changed(memory, large.Array + 32), large.Array,
            (_, _) => published = true);
        Assert.IsFalse(published);
        await WildsAilmentScan.ReadAsync(memory, large.Array, (samples, complete) =>
        {
            published = true;
            Assert.AreEqual(30, samples.Length);
            Assert.IsFalse(complete);
        });
        Assert.IsTrue(published);
    }
}
