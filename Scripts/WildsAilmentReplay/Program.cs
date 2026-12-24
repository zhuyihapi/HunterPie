using HunterPie.Integrations.Tests;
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
foreach (int count in new[] { 4, 16, 30 })
{
    string scenario = $"slots{count}";
    using var fixture = new WildsAilmentFixture(count);
    void Check(int index, MHWildsAilment status, MHWildsBuildUp? buildup)
    {
        if (status.Id != index || status.Timer.Max != 60 || status.Timer.Current != index ||
            status.IsActive != 1 || buildup?.Current != index + 1 || buildup?.Max != 100)
            throw new InvalidOperationException();
    }
    void Publish(ReadOnlySpan<WildsAilmentScan.Sample> samples, bool complete)
    {
        if (!complete || samples.Length != count) throw new InvalidOperationException();
        for (int i = 0; i < count; i++)
            Check(i, samples[i].Status, samples[i].BuildUp);
    }
    async Task Scan(bool batch)
    {
        if (batch)
        {
            bool published = false;
            await WildsAilmentScan.ReadAsync(memory, fixture.Array, (samples, complete) =>
            {
                Publish(samples, complete);
                published = true;
            });
            if (!published) throw new InvalidOperationException();
            return;
        }

        int index = 0;
        await foreach (var status in memory.ReadArrayOfPtrsSafeAsync<MHWildsAilment>(fixture.Array, 30))
            Check(index++, status, await status.BuildUpPointer.Deref(memory));
        if (index != count) throw new InvalidOperationException();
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
