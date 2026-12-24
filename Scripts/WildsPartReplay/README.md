# Wilds part scan replay

Follow-up to [#5](https://github.com/zhuyihapi/HunterPie/issues/5). Run on Windows x64 with .NET 10 from the repository root.

```powershell
dotnet run -c Release --project Scripts/WildsPartReplay
```

The legacy loop reproduces the blocking Collect, list merges, Zip and both value reads in 752bea95. Both paths read the same test-owned process memory through WindowsMemory. Each call checks slot order, reset counts, break flags, multipliers, progress and both words of both health fields. The new path also rereads pointer tables to reject changes during the scan.

Each scenario warms both paths for 300 calls each, then alternates order across three rounds of 300 calls per path. Bytes are process-wide GC.GetTotalAllocatedBytes deltas across awaited work, including result verification. Times include worker scheduling. See [individual measurements](results.csv). Medians follow.

| Regular + severable | Bytes/call legacy to batch | Mean us legacy to batch | p95 us legacy to batch |
|---|---:|---:|---:|
| 4 + 0 | 15,923 to 1,432 | 105.59 to 15.66 | 196.20 to 20.30 |
| 16 + 2 | 67,599 to 4,008 | 281.33 to 40.04 | 485.30 to 63.30 |
| 32 + 4 | 127,665 to 7,320 | 505.52 to 71.34 | 785.70 to 88.00 |

This isolates the read phase of GetPartsAsync. It excludes root pointer resolution, value interpretation by the existing game service, entity updates, event subscribers and rendering. Sample counts are synthetic. Results do not attribute the allocation gap to this method or predict live CPU, scan tails, damage accuracy or HUD responsiveness. Keep 02617e60 as the live reference and measure five-monster and eight-member routes separately. No cadence changes.
