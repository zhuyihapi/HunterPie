# Wilds ailment scan replay

Follow-up to [#5](https://github.com/zhuyihapi/HunterPie/issues/5). Run on Windows x64 with .NET 10 from the repository root.

```powershell
dotnet run -c Release --project Scripts/WildsAilmentReplay
```

The legacy loop reproduces the pointer enumeration and buildup reads in 752bea95. Both paths read the same test-owned process memory through WindowsMemory. Each call checks slot order, timer, activity and buildup data. The new path also rereads pointer tables to reject changes during the scan.

Each scenario warms both paths for 300 calls each, then alternates order across three rounds of 300 calls per path. Bytes are process-wide GC.GetTotalAllocatedBytes deltas across awaited work, including result verification. Times include worker scheduling. See [individual measurements](results.csv). Medians follow.

| Slots | Bytes/call legacy to batch | Mean us legacy to batch | p95 us legacy to batch |
|---|---:|---:|---:|
| 4 | 9,224 to 712 | 53.61 to 11.18 | 89.70 to 15.70 |
| 16 | 31,403 to 712 | 172.82 to 30.72 | 330.80 to 40.50 |
| 30 | 57,273 to 712 | 307.89 to 47.35 | 439.60 to 60.60 |

This isolates the read phase of GetAilmentsAsync. It excludes root pointer resolution, definition lookup and entity matching, entity updates, event subscribers and rendering. Sample counts are synthetic. Results do not attribute the allocation gap to this method or predict live CPU, scan tails, damage accuracy or HUD responsiveness. Keep 02617e60 as the live reference and measure five-monster and eight-member routes separately. No cadence changes.
