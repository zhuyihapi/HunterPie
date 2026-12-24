using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Crypto;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy.Data;
using System.Runtime.InteropServices;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;

internal static class WildsPartScan
{
    // Defensive bound for untrusted array lengths, including the severable tail.
    private const int Limit = 256;
    private static readonly nint Payload = Marshal.OffsetOf<MHWildsEncryptedFloat>(nameof(MHWildsEncryptedFloat.Parts));

    internal readonly record struct Sample(int Resets, MHWildsPartBreak Break,
        MHWildsEncryptedFloat Health, MHWildsEncryptedFloat MaxHealth)
    {
        internal UpdatePartData ToUpdate(float health, float maxHealth) => new()
        {
            IsBreakable = Break.IsEnabled && !Break.IsSeverable,
            IsSeverable = Break.IsEnabled && Break.IsSeverable,
            BreakMultiplier = Break.HealthMultiplier,
            MaxBreaks = Break.MaxBreaks,
            Breaks = Break.Breaks,
            Health = health,
            MaxHealth = maxHealth,
            HealthResetCount = Resets
        };
    }

    internal static Task<Sample[]?> ReadAsync(IMemoryBlockReader memory, MHWildsMonsterPartData data) =>
        Task.Run(() => Read(memory, data));

    private static Sample[]? Read(IMemoryBlockReader memory, MHWildsMonsterPartData data)
    {
        Span<nint> parts = stackalloc nint[Limit];
        Span<nint> breaks = stackalloc nint[Limit];
        int count = ReadGroup(memory, data.PartsPointer, data.BreakablePartsAssociationPointer, parts, breaks);
        if (count < 0)
            return null;

        int regular = count;
        bool hasTail = data.SeverablePartsPointer != 0 || data.SeverablePartsAssociationPointer != 0;
        if (hasTail)
        {
            int tail = ReadGroup(memory, data.SeverablePartsPointer, data.SeverablePartsAssociationPointer,
                parts[count..], breaks[count..]);
            if (tail < 0)
                return null;
            count += tail;
        }

        // Never compress a missing slot or publish a partially read group.
        var result = new Sample[count];
        Span<MHWildsPartHealth> part = stackalloc MHWildsPartHealth[1];
        Span<MHWildsPartBreak> progress = stackalloc MHWildsPartBreak[1];
        for (int i = 0; i < count; i++)
        {
            if (!memory.TryRead(parts[i], part) || !memory.TryRead(breaks[i], progress) ||
                !ReadValue(memory, part[0].HealthPointer, out var health) ||
                !ReadValue(memory, part[0].MaxHealthPointer, out var maximum))
                return null;
            result[i] = new(part[0].Count, progress[0], health, maximum);
        }
        // Discard a snapshot if a list changed while following its pointers.
        if (!Matches(memory, data.PartsPointer, data.BreakablePartsAssociationPointer, parts[..regular], breaks[..regular]) ||
            (hasTail && !Matches(memory, data.SeverablePartsPointer, data.SeverablePartsAssociationPointer,
                parts[regular..count], breaks[regular..count])))
            return null;
        return result;
    }

    private static bool Matches(IMemoryBlockReader memory, nint parts, nint breaks,
        ReadOnlySpan<nint> expectedParts, ReadOnlySpan<nint> expectedBreaks)
    {
        Span<nint> currentParts = stackalloc nint[expectedParts.Length];
        Span<nint> currentBreaks = stackalloc nint[expectedBreaks.Length];
        return ReadGroup(memory, parts, breaks, currentParts, currentBreaks) == expectedParts.Length &&
            expectedParts.SequenceEqual(currentParts) && expectedBreaks.SequenceEqual(currentBreaks);
    }

    private static int ReadGroup(IMemoryBlockReader memory, nint parts, nint breaks,
        Span<nint> partSlots, Span<nint> breakSlots)
    {
        Span<int> length = stackalloc int[1];
        if (parts == 0 || !memory.TryRead(parts + 0x1C, length))
            return -1;
        int count = length[0];
        if (count == 0)
            return 0;
        // Association arrays can have unused entries beyond the health array.
        if (count < 0 || count > partSlots.Length || breaks == 0 ||
            !memory.TryRead(breaks + 0x1C, length) || length[0] < count ||
            !memory.TryRead(parts + 0x20, partSlots[..count]) ||
            !memory.TryRead(breaks + 0x20, breakSlots[..count]))
            return -1;
        return count;
    }

    private static bool ReadValue(IMemoryBlockReader memory, nint address, out MHWildsEncryptedFloat value)
    {
        // Same inline two-word field as the marshalled structure. The service
        // still receives its original type and owns all value interpretation.
        value = new() { Parts = new ulong[2] };
        return address != 0 && memory.TryRead(address + Payload, value.Parts.AsSpan());
    }
}
