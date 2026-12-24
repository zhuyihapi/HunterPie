using HunterPie.Core.Utils;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Party;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Player;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Platforms.Windows.Memory;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Globalization;

// Isolated damage phase. No chart, player data, external process or production logs.
internal sealed class Replay(WindowsMemory Memory)
{
    private const int MAX_DAMAGE_HISTORY_SIZE = 100;
    private readonly MHWildsMonsterTargetKeyManager _monsterTargetKeyManager = new();

    // Frozen baseline from 25d03c2a.
    private async Task<float> GetHistoricalPlayerDamage(nint damageHistoryPointer)
    {
        MHWildsDamageHistory damageHistory = await Memory.ReadAsync<MHWildsDamageHistory>(damageHistoryPointer);

        if (damageHistory.Size <= 0)
            return 0;

        int offset = 0x20;
        int damageHistorySafeSize = damageHistory.Size;
        // The history array grows infinitely and stores the damage done to each monster individually
        // we don't need to actually read every monster damage as some of the monsters might not even be in the map anymore
        // This also handles invalid memory addresses that sometimes makes HunterPie read insanely high lengths
        if (damageHistorySafeSize > MAX_DAMAGE_HISTORY_SIZE)
        {
            offset += sizeof(long) * (damageHistorySafeSize - MAX_DAMAGE_HISTORY_SIZE);
            damageHistorySafeSize = MAX_DAMAGE_HISTORY_SIZE;
        }

        nint[] damagePointers = await Memory.ReadAsync<nint>(
            address: damageHistory.Elements + offset,
            count: damageHistorySafeSize
        );
        IAsyncEnumerable<MHWildsTargetDamage> damageEnumerable = damagePointers.AsParallel()
            .Select(async it => await Memory.ReadAsync<MHWildsTargetDamage>(it))
            .ToAsyncEnumerable();

        float totalDamage = 0;

        await foreach (MHWildsTargetDamage targetDamage in damageEnumerable)
        {
            bool hasQuestTargets = _monsterTargetKeyManager.HasQuestTargets();
            bool isInExpedition = !hasQuestTargets && _monsterTargetKeyManager.IsMonster(targetDamage.TargetKey);
            bool isInQuest = hasQuestTargets && _monsterTargetKeyManager.IsQuestTarget(targetDamage.TargetKey);

            if (!isInQuest && !isInExpedition)
                continue;

            totalDamage += targetDamage.Damage;
        }

        return totalDamage;
    }

    private async Task<float> Simple(nint address, int width)
    {
        var h = await Memory.ReadAsync<MHWildsDamageHistory>(address);
        if (h.Size <= 0)
            return 0;
        int count = Math.Min(h.Size, 100);
        var pointers = await Memory.ReadAsync<nint>(h.Elements + 32 + (h.Size - count) * 8, count);
        float total = 0;
        var tasks = new Task<MHWildsTargetDamage>[width];
        for (int i = 0; i < count; i += width)
        {
            int n = Math.Min(width, count - i);
            for (int j = 0; j < n; j++)
                tasks[j] = Memory.ReadAsync<MHWildsTargetDamage>(pointers[i + j]);
            for (int j = 0; j < n; j++)
            {
                var hit = await tasks[j];
                if (_monsterTargetKeyManager.HasQuestTargets()
                    ? _monsterTargetKeyManager.IsQuestTarget(hit.TargetKey)
                    : _monsterTargetKeyManager.IsMonster(hit.TargetKey))
                    total += hit.Damage;
            }
        }
        return total;
    }

    // Same batched memory access with the old per-hit target lookups.
    private float Batched(nint address)
    {
        Span<MHWildsDamageHistory> header = stackalloc MHWildsDamageHistory[1];
        if (!Memory.TryRead(address, header) || header[0].Size <= 0)
            return 0;
        int count = Math.Min(header[0].Size, 100);
        Span<nint> pointers = stackalloc nint[count];
        if (!Memory.TryRead(header[0].Elements + 32 + (header[0].Size - count) * 8, pointers))
            return 0;
        Span<MHWildsTargetDamage> hit = stackalloc MHWildsTargetDamage[1];
        float sum = 0;
        foreach (nint p in pointers)
            if (Memory.TryRead(p, hit) && (_monsterTargetKeyManager.HasQuestTargets()
                ? _monsterTargetKeyManager.IsQuestTarget(hit[0].TargetKey)
                : _monsterTargetKeyManager.IsMonster(hit[0].TargetKey)))
                sum += hit[0].Damage;
        return sum;
    }

    private static readonly int[] Offsets = [0];

    private Task<float> History(string variant, nint address) => variant switch
    {
        "legacy" => GetHistoricalPlayerDamage(address),
        "simple" => Simple(address, 1),
        "width8" => Simple(address, 8),
        "batch" => Task.Run(() => Batched(address)),
        "overlap" => WildsDamageHistory.ReadAsync(Memory, _monsterTargetKeyManager, address, DamageSource.Npc, 0),
        _ => throw new InvalidOperationException()
    };

    private async Task VerifyTransitions(nint[] entries)
    {
        // A changing roster reuses the same synthetic slots. Compare every
        // surviving member against both the frozen path and explicit totals.
        async Task Step(params (int Member, float Sync, float Expected)[] roster)
        {
            for (int slot = 0; slot < roster.Length; slot++)
            {
                var (id, sync, expected) = roster[slot];
                nint address = entries[id];
                float baseline = sync > 0 ? sync : await GetHistoricalPlayerDamage(address);
                float current = await WildsDamageHistory.PlayerAsync(Memory, _monsterTargetKeyManager,
                    address + 48, sync, slot == 0 ? DamageSource.Local : DamageSource.Remote, slot, Offsets);
                if (current != expected || baseline != expected)
                    throw new InvalidDataException("Transition mismatch");
            }
        }
        void Set(int id, float amount)
        {
            nint p = entries[id];
            Marshal.WriteIntPtr(p, 48, p);
            Marshal.StructureToPtr(new MHWildsDamageHistory { Size = 3, Elements = p + 64 }, p, false);
            for (int i = 0; i < 3; i++)
            {
                nint hit = p + 1024 + i * 48;
                Marshal.WriteIntPtr(p + 96 + i * 8, hit);
                Marshal.StructureToPtr(new MHWildsTargetDamage { TargetKey = i < 2 ? 7 : 9, Damage = amount + i }, hit, false);
            }
        }
        Set(0, 10);
        Set(1, 20);
        Set(2, 30);
        await Step((0, 0, 21), (1, -1, 41));
        await Step((0, 0, 21), (1, -1, 41));
        _monsterTargetKeyManager.SetQuestTargets([new() { Key = 9 }]);
        await Step((0, 0, 12), (1, -1, 22));
        await Step((0, 500, 500), (2, 0, 32));
        await Step((0, 0, 12));
        await Step();
        _monsterTargetKeyManager.ClearQuestTargets();
        _monsterTargetKeyManager.ClearMonsters();
        await Step((0, 0, 0));
        Set(0, 2);
        _monsterTargetKeyManager.AddMonster(7);
        await Step((0, 0, 5));
    }

    private static async Task Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var process = Process.GetCurrentProcess();
        var replay = new Replay(new WindowsMemory(process.Handle));
        replay._monsterTargetKeyManager.AddMonster(7);
        var entries = new nint[8];
        try
        {
            for (int i = 0; i < entries.Length; i++)
                entries[i] = Marshal.AllocHGlobal(8192);
            await replay.VerifyTransitions(entries);
            Console.WriteLine("variant,round,players,npcs,length,scenario,updates,histories,reads,discardedHistories,bytesPerHistory,bytesPerUpdate,p50us,p95us,p99us,gen2,pauseMs");
            foreach (var (players, npcs) in new[] { (1,0), (4,0), (2,2), (4,4), (8,0), (0,8) })
            foreach (int length in new[] { 0, 1, 10, 100, 107 })
            {
                float[] expected = new float[8];
                for (int i = 0; i < entries.Length; i++)
                {
                    nint p = entries[i];
                    Marshal.StructureToPtr(new MHWildsDamageHistory { Size = length, Elements = p + 64 }, p, false);
                    for (int j = 0; j < length; j++)
                    {
                        nint target = p + 1024 + j * 48;
                        int key = j % 3 == 1 ? 9 : 7;
                        int damage = i + j + 1;
                        Marshal.WriteIntPtr(p + 96 + j * 8, target);
                        Marshal.StructureToPtr(new MHWildsTargetDamage { TargetKey = key, Damage = damage }, target, false);
                        if (key == 7 && j >= length - 100)
                            expected[i] += damage;
                    }
                }
                string[] variants = ["legacy", "simple", "width8", "batch", "overlap", "final"];
                for (int round = 1; round <= 3; round++)
                {
                    if (round > 1)
                        Array.Reverse(variants);
                    foreach (string variant in variants)
                        await replay.Run(entries, expected, players, npcs, length, variant, round, "fallback");
                    if (players == 4 && npcs == 4 && length == 100)
                        foreach (string scenario in new[] { "delay", "discard", "synced" })
                            foreach (string variant in (round == 2 ? new[] { "final", "overlap", "legacy" } : new[] { "legacy", "overlap", "final" }))
                                await replay.Run(entries, expected, players, npcs, length, variant, round, scenario);
                }
            }
        }
        finally
        {
            foreach (var address in entries)
                Marshal.FreeHGlobal(address);
        }
    }

    private async Task Run(nint[] entries, float[] expected, int players, int npcs, int length, string variant, int round, string scenario)
    {
        const int updates = 100;
        int members = players + npcs;
        var times = new double[updates];
        for (int i = 0; i < members; i++)
        {
            Marshal.WriteIntPtr(entries[i], 48, entries[i]);
            Marshal.WriteInt32(entries[i], 56, BitConverter.SingleToInt32Bits(scenario == "synced" ? 500f : i % 2 == 0 ? 0f : -1f));
            Marshal.StructureToPtr(new MHWildsNpcCreation { Id = scenario == "discard" && i == members - 1 ? -1 : 1 },
                entries[i] + 7000, false);
        }
        async Task Update()
        {
            for (int i = 0; i < members; i++)
            {
                nint address = entries[i];
                if (scenario == "delay" && i == 0)
                    await Task.Delay(1);
                float damage;
                if (i < players)
                {
                    float synced = await Memory.ReadAsync<float>(address + 56);
                    if (variant == "final")
                        damage = await WildsDamageHistory.PlayerAsync(Memory, _monsterTargetKeyManager, address + 48, synced,
                            i == 0 ? DamageSource.Local : DamageSource.Remote, i, Offsets);
                    else
                        damage = synced > 0 ? synced : await History(variant, await Memory.ReadPtrAsync(address + 48, Offsets));
                }
                else
                {
                    var npc = new MHWildsNpcPartyMember { ContextPointer = address + 48, CreationParams = address + 7000 };
                    bool valid;
                    if (variant == "final")
                    {
                        var result = await WildsDamageHistory.NpcAsync(Memory, _monsterTargetKeyManager, npc, i - players, Offsets);
                        (valid, damage) = (result.HasValue, result?.Damage ?? 0);
                    }
                    else
                    {
                        var pending = History(variant, await Memory.ReadPtrAsync(npc.ContextPointer, Offsets));
                        valid = (await npc.CreationParams.Deref(Memory)).IsValid();
                        damage = await pending; // Include discarded work in the measurement.
                    }
                    if (valid == (scenario == "discard" && i == members - 1))
                        throw new InvalidDataException("NPC validation mismatch");
                    if (!valid)
                        continue;
                }
                if (damage != (scenario == "synced" && i < players ? 500 : expected[i]))
                    throw new InvalidDataException("Damage mismatch");
            }
        }
        for (int i = 0; i < 10; i++)
            await Update();
        long bytes = GC.GetTotalAllocatedBytes(true);
        int gen2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        for (int i = 0; i < updates; i++)
        {
            long start = Stopwatch.GetTimestamp();
            await Update();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        bytes = GC.GetTotalAllocatedBytes(true) - bytes;
        gen2 = GC.CollectionCount(2) - gen2;
        pause = GC.GetTotalPauseDuration() - pause;
        Array.Sort(times);
        int histories = members - (scenario == "synced" ? players : 0) - (scenario == "discard" && variant == "final" ? 1 : 0);
        int discarded = scenario == "discard" && variant != "final" ? 1 : 0;
        int reads = members + histories + histories * (length == 0 ? 1 : 2 + Math.Min(length, 100));
        Console.WriteLine($"{variant},{round},{players},{npcs},{length},{scenario},{updates},{histories},{reads},{discarded},{bytes/(double)updates/histories:F1},{bytes/(double)updates:F1},{times[49]:F1},{times[94]:F1},{times[98]:F1},{gen2},{pause.TotalMilliseconds:F3}");
    }
}
