using HunterPie.Core.Address.Map;
using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Player;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Party;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using System.Diagnostics;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;

internal enum DamageSource { Local, Remote, Npc }

internal static class WildsDamageHistory
{
    internal const int Limit = 100;

    public static async Task<float> PlayerAsync(IMemoryAsync memory, MHWildsMonsterTargetKeyManager targets,
        nint player, float synced, DamageSource source, int slot, int[]? offsets = null)
    {
        if (synced > 0)
            return synced;
        nint history = player == 0 ? 0 :
            await memory.ReadPtrAsync(player, offsets ?? AddressMap.GetOffsets("Player::DamageHistory"));
        return await ReadAsync(memory, targets, history, source, slot);
    }

    public static async Task<(MHWildsNpcCreation Creation, float Damage)?> NpcAsync(IMemoryAsync memory,
        MHWildsMonsterTargetKeyManager targets, MHWildsNpcPartyMember npc, int slot, int[]? offsets = null)
    {
        // Invalid creation data used to leave an unobserved history task running.
        if (npc.ContextPointer == 0 ||
            await memory.TryReadArrayAsync<MHWildsNpcCreation>(npc.CreationParams.Address, 1) is not [var creation] ||
            !creation.IsValid())
        {
            WildsTrace.Current?.Damage.RejectNpc();
            return null;
        }

        nint history = await memory.ReadPtrAsync(npc.ContextPointer, offsets ?? AddressMap.GetOffsets("Npc::DamageHistory"));
        return (creation, await ReadAsync(memory, targets, history, DamageSource.Npc, slot));
    }

    public static Task<float> ReadAsync(IMemoryBlockReader memory, MHWildsMonsterTargetKeyManager targets,
        nint address, DamageSource source, int slot)
    {
        var stats = WildsTrace.Current?.Damage;
        long start = stats == null ? 0 : Stopwatch.GetTimestamp();
        return Task.Run(() =>
        {
            var result = Read(memory, targets, address);
            stats?.Record(source, slot, result, Stopwatch.GetElapsedTime(start));
            return result.Damage;
        });
    }

    internal readonly record struct Sample(float Damage, int Length, int Reads, int Failed);

    // Exactly one worker per history. The stack storage belongs to that call,
    // even when the next scan or a replacement member uses the same slot.
    internal static Sample Read(IMemoryBlockReader memory, MHWildsMonsterTargetKeyManager targets, nint address)
    {
        Span<MHWildsDamageHistory> header = stackalloc MHWildsDamageHistory[1];
        if (address == 0 || !memory.TryRead(address, header))
            return new(0, 0, address == 0 ? 0 : 1, 1);
        int length = header[0].Size;
        if (length <= 0)
            return new(0, 0, 1, length < 0 ? 1 : 0);

        int count = Math.Min(length, Limit);
        long offset = 0x20L + (long)(length - count) * sizeof(long);
        nint elements = header[0].Elements;
        if (elements <= 0 || elements > nint.MaxValue - offset - count * sizeof(long))
            return new(0, length, 1, 1);

        Span<nint> pointers = stackalloc nint[count];
        if (!memory.TryRead(elements + (nint)offset, pointers))
            return new(0, length, 2, 1);

        Span<MHWildsTargetDamage> hits = stackalloc MHWildsTargetDamage[count];
        int reads = 2, valid = 0;
        foreach (nint pointer in pointers)
        {
            if (pointer == 0)
                continue;
            reads++;
            if (memory.TryRead(pointer, hits.Slice(valid, 1)) && float.IsFinite(hits[valid].Damage))
                valid++;
        }
        return new(targets.SumDamage(hits[..valid]), length, reads, count - valid);
    }
}
