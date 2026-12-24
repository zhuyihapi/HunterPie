# Wilds damage replay

Run `dotnet run --project Scripts/WildsDamageReplay/Replay.csproj -c Release` on Windows x64. Only synthetic records allocated by this process are read. Run outside CI and redirect the executable's stdout to CSV for analysis. The project uses the test assembly name for access to the same internal Windows reader as the Core fixtures.

[Individual runs](results.csv) use the damage path from commit `25d03c2a43dabef5026dc508a6b131a022eb2cf6` as the frozen baseline. The fixture includes one synthetic synchronized float read per player or one creation record per NPC, a one-hop history pointer lookup when needed, and the history header, pointer array and hits. It excludes unrelated party fields, game-specific chain depth, rendering, charts and logging. Every update processes every member. No sampling stride, cache or skipped polling intervals.

## Reading the matrix

Three rounds run in forward, reverse and forward order. Each cell warms up for 10 party updates then times 100. The CSV lists one row per round. Wall times in microseconds use nearest ranks over complete party damage updates. Process-wide managed bytes from `GC.GetTotalAllocatedBytes(true)` include async continuations and discarded work, divided by updates and by histories actually started. Empty histories count. Gen 2 collections and GC pause milliseconds cover each timed block. The process is shared across cells so collections can reflect earlier work.

- `legacy` reproduces PLINQ and async wrappers. `simple` reads sequentially without them. `width8` uses at most eight pending entry tasks.
- `batch` uses one worker, stack buffers and per-entry target lookups. `overlap` uses the production history reader with one consistent target set, retaining the old NPC creation overlap. This includes production validation and diagnostics checks. `final` uses the production player and NPC helpers with creation validation first. Differences between adjacent variants include their task and validation overhead.
- The player scanner accepts up to four human players. Eight players and eight NPCs isolate costs as synthetic stress cases. They do not infer the composition of any hunt. The first player is local. The remainder are remote. NPCs use history directly.
- `fallback` alternates zero (missing) and negative sync values. `synced` gives players a positive value. `delay` adds a requested 1 ms wait before the first sync read, subject to Windows timer granularity. `discard` rejects the last NPC. Even the legacy path awaits the abandoned result before measurement ends.
- Histories, discarded histories and reads are per-update counts derived from the fixed valid fixture. Each started history has one pointer lookup, one header, and for nonempty histories one pointer list and up to 100 target reads. Production counters instead count observed reads starting at the header. Invalid and partial reads use deterministic tests, since the legacy reader cannot reliably classify failed reads.
- Independent expected damage is checked after every update. The transition replay also checks the original reader against the production path for every remaining slot through repeated hits, quest/expedition changes, recovery, replacement, disconnect and a new hunt. The Core tests cover blocked and partial reads and party publication.

## Three-round medians at 100 entries

| Players / NPCs | Variant | B/history | B/update | p50 / p95 / p99 us | p95 range us | Gen 2 | Pause ms |
|---|---|---:|---:|---|---|---:|---:|
| 8 / 0 | legacy | 193962 | 1551695 | 877 / 1422 / 1660 | 1352-1459 | 0 | 4.965 |
| 8 / 0 | final | 1246 | 9968 | 270 / 459 / 487 | 380-607 | 0 | 0 |
| 4 / 4 | legacy | 194117 | 1552933 | 539 / 913 / 1077 | 892-1064 | 0 | 3.767 |
| 4 / 4 | final | 1250 | 10000 | 266 / 328 / 452 | 321-409 | 0 | 0 |
| 0 / 8 | legacy | 194258 | 1554064 | 797 / 1300 / 1586 | 1226-1548 | 0 | 5.151 |
| 0 / 8 | final | 1254 | 10032 | 433 / 617 / 738 | 592-664 | 0 | 0 |

In the mixed discard case, validating first avoided one discarded history and reduced modeled reads from 832 to 729. Median p95 went from 405 us with overlap to 325 us. With all players synchronized only the four NPC histories ran. Delayed mixed p95 was 16.59 ms legacy and 16.26 ms final. Empty player-only histories showed higher median p95 at one player (14.7 to 36.1 us) and four players (34.7 to 50.3 us). These short runs cannot establish live GC trends. Two measured legacy blocks recorded one Gen 2 collection apiece. All other blocks recorded zero.

For live comparison use the [#5 reference](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7996935583) separately. Match party composition, targets, profiling and hunt phases before comparing minutes 0-3 and 12-15. The historical 31.32% allocation tick share is not a byte share or a direct measurement of this call site.
