using HunterPie.Core.Domain.Memory;
using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;

internal static class WildsAilmentScan
{
    private const int Limit = 30;
    internal readonly record struct Sample(MHWildsAilment Status, MHWildsBuildUp? BuildUp);
    internal delegate void Publish(ReadOnlySpan<Sample> samples, bool complete);

    internal static Task ReadAsync(IMemoryBlockReader memory, nint array, Publish publish) =>
        Task.Run(() => Read(memory, array, publish));

    private static void Read(IMemoryBlockReader memory, nint array, Publish publish)
    {
        Span<int> length = stackalloc int[1];
        if (array == 0 || !memory.TryRead(array + 0x1C, length) || length[0] < 0)
            return;
        int declared = length[0];
        int count = Math.Min(declared, Limit);
        Span<nint> slots = stackalloc nint[count];
        if (count > 0 && !memory.TryRead(array + 0x20, slots))
            return;

        Span<Sample> samples = stackalloc Sample[count];
        Span<MHWildsAilment> status = stackalloc MHWildsAilment[1];
        Span<MHWildsBuildUp> buildup = stackalloc MHWildsBuildUp[1];
        int used = 0;
        foreach (nint slot in slots)
        {
            if (slot == 0 || !memory.TryRead(slot, status))
                continue;

            // A missing buildup object means no buildup. A failed read must
            // not zero a previously valid value or hide a timer transition.
            nint pointer = status[0].BuildUpPointer.Address;
            MHWildsBuildUp? value = pointer == 0 ? new MHWildsBuildUp()
                : memory.TryRead(pointer, buildup) ? buildup[0] : null;
            samples[used++] = new(status[0], value);
        }

        Span<nint> current = stackalloc nint[count];
        if (!memory.TryRead(array + 0x1C, length) || length[0] != declared ||
            (count > 0 && (!memory.TryRead(array + 0x20, current) || !slots.SequenceEqual(current))))
            return;

        publish(samples[..used], used == declared);
    }

    internal static void Apply(List<MHWildsMonsterAilment> entities, ReadOnlySpan<Sample> samples,
        bool complete, Func<int, AilmentDefinition?> lookup, Action<MHWildsMonsterAilment> found)
    {
        // Array positions can change. Keep the original entity and its event
        // subscriptions for each definition, including across inactive periods.
        for (int i = 0; i < samples.Length; i++)
        {
            ref readonly var sample = ref samples[i];
            int id = sample.Status.Id;
            if (!CanApply(samples, i))
                continue;

            MHWildsMonsterAilment? entity = null;
            foreach (var existing in entities)
            {
                if (existing.Definition.Id == id)
                {
                    entity = existing;
                    break;
                }
            }

            bool isNew = entity == null;
            if (entity == null)
            {
                if (lookup(id) is not { } definition)
                    continue;
                entity = new(definition);
                entities.Add(entity);
            }

            entity.Update(sample.Status);
            if (sample.BuildUp is { } value)
                entity.Update(value);
            if (isNew)
                found(entity);
        }

        // Only a complete snapshot can confirm that a status disappeared.
        if (!complete)
            return;
        foreach (var entity in entities)
        {
            bool present = false;
            foreach (ref readonly var sample in samples)
            {
                if (sample.Status.Id == entity.Definition.Id)
                {
                    present = true;
                    break;
                }
            }
            if (!present)
            {
                entity.Update(default(MHWildsAilment));
                entity.Update(default(MHWildsBuildUp));
            }
        }
    }

    // Resolve duplicates before the first mutation. Conflicts still count as
    // present for expiry, but cannot generate alternating activation events.
    private static bool CanApply(ReadOnlySpan<Sample> samples, int index)
    {
        ref readonly var current = ref samples[index];
        for (int i = 0; i < samples.Length; i++)
        {
            ref readonly var other = ref samples[i];
            if (i == index || other.Status.Id != current.Status.Id)
                continue;
            if (i < index || other.Status.IsActive != current.Status.IsActive ||
                other.Status.Timer.Current != current.Status.Timer.Current ||
                other.Status.Timer.Max != current.Status.Timer.Max ||
                other.BuildUp?.Current != current.BuildUp?.Current ||
                other.BuildUp?.Max != current.BuildUp?.Max)
                return false;
        }
        return true;
    }
}
