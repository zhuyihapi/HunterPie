using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Crypto;
using HunterPie.Integrations.Tests;
using HunterPie.Core.Utils;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Utils;
using HunterPie.Platforms.Windows.Memory;
using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var process = Process.GetCurrentProcess();
var memory = new WindowsMemory(process.Handle);
Console.WriteLine("scenario,round,variant,calls,bytesPerCall,meanUs,p95Us");
foreach (var (scenario, regular, tail) in new[] { ("small", 4, 0), ("mixed", 16, 2), ("large", 32, 4) })
{
    using var fixture = new WildsPartFixture(regular, tail);
    var data = fixture.Data;
    void Check(int index, int resets, MHWildsPartBreak progress, MHWildsEncryptedFloat health, MHWildsEncryptedFloat max)
    {
        if (resets != index || progress.Breaks != index % 2 || progress.IsSeverable != (index >= regular) ||
            !progress.IsEnabled || progress.MaxBreaks != 2 || progress.HealthMultiplier != 2 ||
            health.Parts[0] != (ulong)index + 1 || health.Parts[1] != (ulong)index + 2 ||
            max.Parts[0] != (ulong)index + 3 || max.Parts[1] != (ulong)index + 4)
            throw new InvalidOperationException();
    }
    async Task Scan(bool batch)
    {
        if (batch)
        {
            var samples = await WildsPartScan.ReadAsync(memory, data);
            if (samples.Length != regular + tail) throw new InvalidOperationException();
            for (int i = 0; i < samples.Length; i++)
                Check(i, samples[i].Resets, samples[i].Break, samples[i].Health, samples[i].MaxHealth);
            return;
        }

        var parts = memory.ReadArrayOfPtrsAsync<MHWildsPartHealth>(data.PartsPointer).Collect();
        var breaks = memory.ReadArrayOfPtrsSafeAsync<MHWildsPartBreak>(data.BreakablePartsAssociationPointer, parts.Count).Collect();
        if (tail > 0)
        {
            var extra = memory.ReadArrayOfPtrsAsync<MHWildsPartHealth>(data.SeverablePartsPointer).Collect();
            var extraBreaks = memory.ReadArrayOfPtrsSafeAsync<MHWildsPartBreak>(data.SeverablePartsAssociationPointer, extra.Count).Collect();
            parts.AddRange(extra);
            breaks.AddRange(extraBreaks);
        }
        int index = 0;
        foreach (var (part, progress) in parts.Zip(breaks))
        {
            var health = await memory.ReadAsync<MHWildsEncryptedFloat>(part.HealthPointer);
            var maximum = await memory.ReadAsync<MHWildsEncryptedFloat>(part.MaxHealthPointer);
            Check(index++, part.Count, progress, health, maximum);
        }
        if (index != regular + tail) throw new InvalidOperationException();
    }

    const int calls = 300;
    var durations = new double[calls];
    for (int round = 0; round <= 3; round++)
    {
        foreach (bool batch in new[] { round % 2 == 0, round % 2 != 0 })
        {
            long before = GC.GetTotalAllocatedBytes(true);
            for (int i = 0; i < calls; i++)
            {
                long start = Stopwatch.GetTimestamp();
                await Scan(batch);
                durations[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            }
            long bytes = GC.GetTotalAllocatedBytes(true) - before;
            if (round == 0) continue;
            Array.Sort(durations);
            Console.WriteLine($"{scenario},{round},{(batch ? "batch" : "legacy")},{calls},{bytes/(double)calls:F1},{durations.Average():F2},{durations[284]:F2}");
        }
    }
}
