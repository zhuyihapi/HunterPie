using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Collections;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

internal static class MonsterListSnapshot
{
    // Null means unknown. Only a successful read can report an empty list.
    public static async Task<nint[]?> ReadAsync(IMemoryReaderAsync memory, nint address, WildsStage? stage = null)
    {
        nint[]? Report(nint[]? values, WildsReason unavailable)
        {
            if (stage != null)
                WildsTrace.Current?.Snapshot(stage, values, unavailable);
            return values;
        }

        if (address == 0)
            return Report(null, WildsReason.MissingList);

        var header = await memory.TryReadArrayAsync<MHWildsDynamicArray>(address, 1);
        if (header is not [var list])
            return Report(null, WildsReason.HeaderUnavailable);
        if (list.Count is < 0 or > 700)
            return Report(null, WildsReason.InvalidCount);

        if (list.Count == 0)
            return Report([], WildsReason.Empty);

        if (list.Elements == 0)
            return Report(null, WildsReason.MissingElements);

        var entries = await memory.TryReadArrayAsync<nint>(list.Elements + 0x20, list.Count);
        return Report(entries, WildsReason.PayloadUnavailable);
    }
}
