# Windows acquisition replay (#2)

Run on Windows x64 with .NET 10 in Release. Set `HUNTERPIE_READ_REPLAY=1` and run `dotnet test tests/HunterPie.Platforms.Tests -c Release --filter FullyQualifiedName~ReadReplayTest --logger "console;verbosity=detailed"`. The test reads only a local synthetic allocation. Each worker pass consumes 512 groups of 16 consecutive Int32s. Every result must sum to 69,632. Run zero warms each mode, then reverse order on run two. Primary measure is elapsed time for equal work. Require non-overlapping ranges and no worse worst-run group p99 before considering a migration. Process-wide allocation includes test-host noise.

| Scenario | Mode | Elapsed ms across runs | Group p99 µs across runs | Allocated bytes range |
|---|---|---|---|---|
| Fast | 0 async scalar | 45.656 / 52.635 / 41.370 | 777.7 / 322.1 / 269.3 | 3603560–3607696 |
| Fast | 1 worker scalar | 5.436 / 4.506 / 5.343 | 17.5 / 12.1 / 35.9 | 0 |
| Fast | 2 worker block | 0.300 / 0.313 / 0.303 | 0.7 / 0.8 / 0.7 | 0 |
| Slow | 0 async scalar | 1022.574 / 993.354 / 995.157 | 16172.8 / 15990.1 / 16033.1 | 3602944–3605296 |
| Slow | 1 worker scalar | 993.621 / 995.466 / 992.044 | 16147.8 / 16394.6 / 15914.0 | 40 |
| Slow | 2 worker block | 988.328 / 991.813 / 994.286 | 16056.5 / 16236.8 / 16112.3 | 40–2008 |

The slow workload requests a 1 ms worker sleep every eighth group. Actual waits approached 16 ms. This models a delayed dependency without simulating page faults or concurrent game activity. Slow ranges overlap. Retain async adapter entry points and restrict synchronous batches to known contiguous layouts on workers. Do not infer frame timing or parallel scanner throughput from serial reads.

The HunterPie.Memory meter exposes native.reads for optional listeners. It counts attempted Windows reads including failed calls and each pointer hop. No addresses or contents are emitted. Failed primitive and structure reads return a zeroed array of the requested length for legacy callers. Use TryRead or TryReadArrayAsync when zero is meaningful. Primitive arrays now read their managed element widths, including one-byte Boolean and two-byte Char. Roll back the WindowsMemory changes together if an adapter assumes a different layout.
