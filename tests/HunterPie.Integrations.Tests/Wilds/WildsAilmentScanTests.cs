using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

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

    [TestMethod]
    public async Task ConflictingSlotsPreservePriorStateUntilUnambiguousRecovery()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds uses Windows x64");
        using var process = Process.GetCurrentProcess();
        var memory = new WindowsMemory(process.Handle);
        using var fixture = new WildsAilmentFixture(3);
        var entities = new List<MHWildsMonsterAilment>();
        Task Scan() => WildsAilmentScan.ReadAsync(memory, fixture.Array,
            (samples, complete) => WildsAilmentScan.Apply(entities, samples, complete,
                id => new() { Id = id, String = $"status{id}" }, _ => { }));

        fixture.Set(0, 2);
        fixture.Set(1, 2, active: 0);
        fixture.Set(2, 3);
        await Scan();
        Assert.AreEqual(1, entities.Count);
        var unaffected = entities[0];
        Assert.AreEqual(3, unaffected.Definition.Id);

        fixture.Set(1, 2);
        await Scan();
        var status = entities[1];
        Assert.AreEqual(1, status.Counter);
        int timers = 0, counters = 0;
        status.OnTimerUpdate += (_, _) => timers++;
        status.OnCounterUpdate += (_, _) => counters++;
        for (int order = 0; order < 2; order++)
        {
            fixture.Set(0, 2, active: order);
            fixture.Set(1, 2, active: 1 - order);
            fixture.Set(2, 3, active: order);
            for (int pass = 0; pass < 5; pass++)
                await Scan();
            Assert.AreEqual(57f * order, unaffected.Timer);
            Assert.AreEqual(58f, status.Timer);
            Assert.AreEqual(1, status.Counter);
            Assert.AreEqual(0, timers);
            Assert.AreEqual(0, counters);
        }

        fixture.Set(1, 3);
        Marshal.WriteInt32(fixture.Array, 28, 2);
        await Scan();
        Assert.AreEqual(0, timers);
        fixture.Set(0, 2, active: 0);
        await Scan();
        Assert.AreEqual(0f, status.Timer);
        fixture.Set(0, 2);
        await Scan();
        Assert.AreEqual(2, status.Counter);
        Assert.AreEqual(2, timers);
        Assert.AreEqual(1, counters);
    }
}
