using HunterPie.Core.Domain.Memory;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Collections;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

internal static class MonsterListSnapshot
{
    // Null means unknown. Only a successful read can report an empty list.
    public static async Task<nint[]?> ReadAsync(IMemoryReaderAsync memory, nint address)
    {
        if (address == 0)
            return null;

        var header = await memory.TryReadArrayAsync<MHWildsDynamicArray>(address, 1);
        if (header is not [var list] || list.Count is < 0 or > 700)
            return null;

        if (list.Count == 0)
            return [];

        if (list.Elements == 0)
            return null;

        return await memory.TryReadArrayAsync<nint>(list.Elements + 0x20, list.Count);
    }
}
