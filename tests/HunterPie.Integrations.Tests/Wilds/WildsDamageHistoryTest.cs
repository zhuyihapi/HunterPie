using HunterPie.Core.Domain.Memory;
using HunterPie.Core.Game.Enums;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Party;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Party.Data;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Player;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Party;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Party.Data;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;
using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

[TestClass]
[DoNotParallelize]
public class WildsDamageHistoryTest
{
    // Simulate a short read that overwrites only part of the destination.
    private sealed class Interrupted(IMemoryBlockReader reader, nint fail) : IMemoryBlockReader
    {
        public bool TryRead<T>(nint address, Span<T> destination) where T : unmanaged
        {
            if (address != fail)
                return reader.TryRead(address, destination);
            MemoryMarshal.AsBytes(destination)[0] = 42;
            return false;
        }
    }

    private sealed class SlowRead(IMemoryBlockReader reader, nint delayed) : IMemoryBlockReader
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Release = new();

        public bool TryRead<T>(nint address, Span<T> destination) where T : unmanaged
        {
            if (address == delayed)
            {
                Started.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException();
            }
            return reader.TryRead(address, destination);
        }
    }

    [TestMethod]
    public async Task HistoryIsBoundedAndIncompleteRecordsCannotReusePreviousData()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds uses Windows x64");
        using var process = Process.GetCurrentProcess();
        var memory = new WindowsMemory(process.Handle);
        var targets = new MHWildsMonsterTargetKeyManager();
        targets.AddMonster(7);
        nint block = Marshal.AllocHGlobal(8192);
        try
        {
            nint table = block + 96;
            void Header(int length) => Marshal.StructureToPtr(
                new MHWildsDamageHistory { Size = length, Elements = block + 64 }, block, false);
            for (int i = 0; i < 107; i++)
            {
                nint hit = block + 1024 + 48 * i;
                Marshal.WriteIntPtr(table + i * 8, hit);
                Marshal.StructureToPtr(new MHWildsTargetDamage { TargetKey = 7, Damage = i + 1 }, hit, false);
            }
            foreach (int size in new[] { -1, 0, 1, 10, 100, 107 })
            {
                Header(size);
                var sample = WildsDamageHistory.Read(memory, targets, block);
                Assert.AreEqual((float)Enumerable.Range(1, Math.Max(0, size)).TakeLast(100).Sum(), sample.Damage);
                Assert.AreEqual(size <= 0 ? 1 : 2 + Math.Min(100, size), sample.Reads);
            }
            Header(3);
            // An outstanding middle entry must not hold the target lock or
            // contaminate a concurrent read, even when both use the same slot.
            var slow = new SlowRead(memory, block + 1072);
            var pending = WildsDamageHistory.ReadAsync(slow, targets, block, DamageSource.Remote, 1);
            try
            {
                await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.AreEqual(6f, await WildsDamageHistory.ReadAsync(memory, targets, block, DamageSource.Remote, 1)
                    .WaitAsync(TimeSpan.FromSeconds(5)));
                targets.SetQuestTargets([new() { Key = 9 }]);
            }
            finally
            {
                slow.Release.Set();
                await pending;
                slow.Release.Dispose();
            }
            Assert.AreEqual(0f, await pending);
            targets.ClearQuestTargets();
            foreach (var bad in new[] { block, table })
                Assert.AreEqual(0f, WildsDamageHistory.Read(new Interrupted(memory, bad), targets, block).Damage);
            Assert.AreEqual(4f, WildsDamageHistory.Read(new Interrupted(memory, block + 1072), targets, block).Damage);
            Marshal.WriteIntPtr(table + 8, 0);
            Marshal.WriteIntPtr(table + 16, 1);
            var partial = WildsDamageHistory.Read(memory, targets, block);
            Assert.AreEqual(1f, partial.Damage);
            Assert.AreEqual(2, partial.Failed);
            Header(int.MaxValue);
            Assert.AreEqual(0f, WildsDamageHistory.Read(new Interrupted(memory,
                table + (nint)((long)(int.MaxValue - 100) * 8)), targets, block).Damage);
            Assert.AreEqual(0f, await WildsDamageHistory.ReadAsync(memory, targets, 0, DamageSource.Remote, 1));
        }
        finally { Marshal.FreeHGlobal(block); }
    }

    [TestMethod]
    public async Task EachPartyUpdateUsesCurrentRosterTargetsAndSyncState()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            Assert.Inconclusive("Wilds uses Windows x64");
        using var process = Process.GetCurrentProcess();
        var memory = new WindowsMemory(process.Handle);
        var targets = new MHWildsMonsterTargetKeyManager();
        var trace = new WildsTrace(TimeProvider.System);
        var party = new MHWildsParty();
        nint block = Marshal.AllocHGlobal(4096);
        int[] offsets = [0];
        trace.Start();
        try
        {
            nint Member(int index) => block + 512 * index;
            void History(int index, int damage)
            {
                nint p = Member(index);
                Marshal.WriteIntPtr(p, p + 32);
                Marshal.StructureToPtr(new MHWildsDamageHistory { Size = 3, Elements = p + 64 }, p + 32, false);
                for (int j = 0; j < 3; j++)
                {
                    nint hit = p + 128 + j * 48;
                    Marshal.WriteIntPtr(p + 96 + j * 8, hit);
                    Marshal.StructureToPtr(new MHWildsTargetDamage { TargetKey = j == 2 ? 9 : 7, Damage = damage + j }, hit, false);
                }
            }
            async Task Step(float sync, params (int Id, int Expected)[] roster)
            {
                party.Update(new UpdateParty { Players = roster.Select(m => Member(m.Id)).ToArray() });
                for (int i = 0; i < roster.Length; i++)
                {
                    nint id = Member(roster[i].Id);
                    float damage = await WildsDamageHistory.PlayerAsync(memory, targets, id, i == 0 ? sync : -1,
                        i == 0 ? DamageSource.Local : DamageSource.Remote, i, offsets);
                    party.Update(new UpdatePartyMember
                    {
                        Id = id, Index = i, IsMyself = i == 0, IsValid = true, Damage = damage,
                        Name = "", Weapon = Weapon.None, HunterRank = 0
                    });
                }
                CollectionAssert.AreEqual(roster.Select(x => x.Expected).ToArray(),
                    party.Members.OrderBy(x => x.Slot).Select(x => x.Damage).ToArray());
            }
            targets.AddMonster(7);
            History(0, 10);
            History(1, 20);
            History(2, 30);
            await Step(500, (0, 500));
            Assert.AreEqual(0, trace.Damage.Summary().Length);
            await Step(0, (0, 21), (1, 41));
            await Step(0, (0, 21), (1, 41));
            targets.SetQuestTargets([new() { Key = 9 }]);
            await Step(0, (0, 12), (1, 22));
            await Step(600, (0, 600), (2, 32));
            Assert.IsFalse(party.Contains(Member(1)));
            await Step(0, (0, 12));
            party.Clear();
            Assert.AreEqual(0, party.Members.Count);
            targets.ClearQuestTargets();
            targets.ClearMonsters();
            await Step(0, (0, 0));
            History(0, 2);
            targets.AddMonster(7);
            await Step(0, (0, 5));

            var npc = new MHWildsNpcPartyMember { ContextPointer = block, CreationParams = block + 320 };
            Marshal.StructureToPtr(new MHWildsNpcCreation { Id = -1 }, block + 320, false);
            Assert.IsNull(await WildsDamageHistory.NpcAsync(memory, targets, npc, 0, offsets));
            Assert.IsFalse(trace.Damage.Summary().Any(s => s.Contains("Npc slot")));
            Marshal.StructureToPtr(new MHWildsNpcCreation { Id = 1 }, block + 320, false);
            var valid = await WildsDamageHistory.NpcAsync(memory, targets, npc, 0, offsets);
            Assert.AreEqual(5f, valid!.Value.Damage);
            var stats = trace.Damage.Summary();
            Assert.IsTrue(stats.Any(s => s.Contains("Npc slot=0 calls=1 entries=3 max=3 reads=5")));
            Assert.IsTrue(stats.Any(s => s.Contains("Remote slot=1 calls=4")));
            Assert.IsTrue(stats.Any(s => s.Contains("Local slot=0 calls=6")));
        }
        finally
        {
            trace.Stop();
            party.Clear();
            Marshal.FreeHGlobal(block);
        }
    }
}
