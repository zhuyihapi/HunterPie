# HunterPie

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows tests](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![Tests passed](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Ftests.json)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml?query=branch%3Amain)
[![Core suite line coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#tests-and-coverage)

This fork of [HunterPie](https://github.com/Haato3o/HunterPie-v2), a Windows overlay for Monster Hunter, focuses on improving performance, streamlining features and components, and strengthening automated testing.

## Performance and offline changes

HunterPie skips rendering work when the overlay is hidden, reduces repeated checks during Wilds monster scans, and batches automatic settings saves.

[Windows x64 tests on .NET 10](https://github.com/zhuyihapi/HunterPie/issues/5) measured individual operations, not in-game FPS.

| Test | Result |
| --- | --- |
| Median allocation per four-hop pointer read | 1,920 → 184 bytes (90.4% less) |
| Median time per four-hop pointer read | 8.45 → 2.58 µs (69.5% reduction) |
| Wilds monster discovery across 20 simulated scans of 700 repeatedly rejected candidates | 3,500 of 14,000 possible checks (75% fewer) |
| 233 rapid settings edits | 1 disk write, preserving the final value |

Game detection, settings, and the overlay run locally. Updates, accounts, telemetry uploads, Discord activity, and automatic save backups are disabled. The only network requests fetch missing monster icons from the HunterPie CDN and cache them locally.


### Requirements

- **Slim (Windows x64)** requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Choose the latest 10.0.x release under **.NET Desktop Runtime** and select **Windows x64**.
- **Self-contained (Windows x64)** includes the runtime.


### Settings

Both Windows builds use `%LOCALAPPDATA%\HunterPie\config.json` for the current Windows user. Paste `%LOCALAPPDATA%\HunterPie` into File Explorer to open the folder. Feature flags and local account settings live in its `internal` subfolder.

On startup HunterPie copies missing settings from the folder containing `HunterPie.exe`. Existing AppData files take priority and the old files stay in place. If you extract the new build to a different folder, copy your old `config.json` next to the new executable before first launch to import it. Later upgrades reuse the AppData copy. Performance logs and cached monster icons stay in the application folder.

### Local Debug recordings

Debug is off by default. In Settings, select **Debug** to record and **Logs** to open the local `PerformanceLogs` folder. **Stop** detaches the recording sources immediately. While the last interval is being saved, selecting **Debug** queues one restart. **Cancel restart** withdraws it.

While recording, Settings shows elapsed time and the output folder. Select **Profile allocations** for a 10-minute capture. **Renew** resets the countdown to 10 minutes in the same window. **End profile** or expiry detaches the listener and keeps Debug running. Starting again creates a new numbered file. Changing quests preserves the recording and countdown. **Stop** ends both. Profiling never starts automatically, including after a restart.

All files share the session filename stem. Times are UTC. Each summary or method timestamp marks the end of a reporting interval, normally about one second, with a final interval at Stop.

| Local file | Measurements |
| --- | --- |
| `*.csv` (summary) | Ordinary Debug includes CPU, memory, GC, UI and scan timing. `allocated_mib` is the process-wide allocated-byte delta in MiB, available even without profiling. |
| `*.scans.csv` | Calls, asynchronous returns, failures and elapsed timings remain active throughout Debug. Only calls starting during profiling read the current thread’s allocated bytes before and after the scanner returns its task. This excludes asynchronous continuations. A synchronous throw has no byte measurement. Rows count calls when they complete, possibly after expiry. `sync_alloc_calls` counts measured calls in each row. `sync_alloc_bytes` is their sum, blank when none were measured and 0 for measured zero. |
| `*.allocations-001.csv`, `-002`, … | Profiling only. The `event` column records `start`, any `renew`, then `expired`, `disable` or `stop`, even for empty captures. Each `sample` row counts runtime allocation ticks by type across the process, including asynchronous work. The timestamp is the drain time. These counts estimate activity and do not measure bytes or exact object counts. |
| `*.events.csv` | [Wilds monster discovery and health bar trace](Docs/WildsTrace.md). First observations, changes and repeated discovery counts. Created only when an event occurs during Debug. |

#### Reading scanner CSV versions

Read each local `*.scans*.csv` segment independently with a CSV parser. The second column identifies the format. Both versions keep the same column order and timing precision.

- **v1** begins with `utc,game,method,`. Each record contains a UTC timestamp and game. Existing files need no conversion.
- **v2** begins with `utc,game_v2,method,`. The first record of every counter drain and every segment contains both values, even when timestamps repeat. A record starting with `,,` uses the last complete pair in that segment. A new pair replaces both values. Game changes always have a complete pair.
- Reset the pair for each file. Reject a leading continuation, a continuation in v1, or a record with just one field missing. Expand before sorting or filtering. Leave other empty fields alone, especially unmeasured allocation bytes.
- **Incident exports** always use the v1 header and repeat both values on every row. Exported `scans.csv` needs no expansion.

For example, these two methods belong to the same interval. The next drain starts a new pair.

```csv
utc,game_v2,method,calls,async_returns,failures,total_ms,avg_ms,max_ms,sync_alloc_bytes,sync_alloc_calls
2026-12-23T07:00:01.0000000Z,MonsterHunterWilds,ScanHealth,18,18,0,0.432,0.024,0.031,,0
,,ScanParts,18,18,0,0.360,0.020,0.028,,0
2026-12-23T07:00:02.0000000Z,MonsterHunterWilds,ScanHealth,19,19,0,0.456,0.024,0.031,,0
```

#### Marking and sharing an incident

1. While Debug is recording, select **Mark incident** in Settings. This flushes available data and requests the previous 10 minutes and next 30 seconds of the current session. Only one marker can be pending. Additional clicks do nothing until export finishes. **Stop** ends collection immediately and saves the available portion. Wait for the saved message before exiting.
2. Open **Logs → Exports** and find the indicated `Incident-…` folder. Check `manifest.json` for build, game and profiling state at the marker, UTC bounds, `HistoryUnavailable`, `FollowUpTruncated`, profiling transitions, row totals and loss counters. An `active_at_start` entry describes profiling already in progress. Coalesced ticks and merged samples indicate reduced time resolution.
3. Check `SourceRevision` alongside the application version in `Build`. Local builds without a Git revision show `local-unknown`. A failed optional profile overlapping the window appears in `IncompleteStreams` with its UTC bounds. Its file is omitted. Other streams remain available.
4. Check `IntervalCoverage` for summary and scanner data. `AvailableEnd` describes recording time. When `UncertainTail` is true, the last complete interval ended at `CoveredThrough` (null if none). The first later drain at `ExcludedIntervalEnd` may mix activity before and after the cutoff. Its `ExcludedScanRows` counts grouped rows, not individual calls. A gap does not imply inactivity.
5. Inspect the CSVs as text. Each stream keeps one header and original row order across segments. Both endpoints are inclusive. Interval rows use their UTC end time. Wilds ranges intersecting the window retain their full timestamps and counts because individual repeat times are unknown. Profiling and Wilds files depend on recorded activity.
6. Review the files before sharing. They contain scanner names and may contain runtime type names. No upload occurs. To share manually, zip just that incident folder and attach it to your report. Exports are outside automatic cleanup and its size limit. Delete them manually when finished. Ignore any unfinished `.partial` folder left by an interruption.

#### Reading and keeping recordings

Each session has a unique stem such as `HunterPie-20261223-102030-123-<guid>`. The first file of each stream uses the names above. Subsequent segments insert `.part000002`, `.part000003`, etc. immediately before `.csv`. Each stream rotates independently before a whole row would push its file over **16 MiB** of UTF-8, including headers and line endings. Rotation flushes and closes the previous file. Each segment repeats the header. A single row larger than the remaining space in an empty segment stays intact in its own segment, subject to the overall budget.

A closed session has a matching `.hp-session` text index. The first line gives the format version, session ID and UTC start. Read the pipe-delimited `S` records as `S|stream|sequence|opened_utc|closed_utc|bytes|last_write_utc_ticks`. Group by stream (`summary`, `scans`, `events`, or a numbered allocation window), sort numerically from 1 and read each CSV with its own header. Concatenate data rows within each stream, preserving file order and checking for missing numbers. Segment times describe the writer. Use the CSV timestamps for measurements. Skip internal `R` reservation lines. The final `C` line gives the UTC end and completion status.

- The recorder budgets **256 MiB** across managed sessions in the top level of `PerformanceLogs`. This includes indexes and conservative reservations for live buffered data. On startup and when reserving more space, it expires sessions closed at least **7 days** ago, then removes the oldest eligible closed sessions needed for the request. Debug off performs no scheduled cleanup.
- Closed recordings count the current lengths of the index and remaining segments. A CSV moved to an export folder no longer consumes recording space. An enlarged CSV counts at its new size. Cleanup checks indexed names, recorded lengths, last-write times and exclusive access to the session data. Before removing unexpired sessions, the recorder checks that the eligible files together can free enough space. Open, changed, missing or linked segments protect the session. Legacy CSVs, unindexed files, similar names and subfolders are outside cleanup. Store exports in a separate folder, for example `PerformanceLogs/Exports`.
- A `.hp-active` journal identifies an active or interrupted session. Its reservation counts against the budget even after a crash. Cleanup leaves it alone. After all HunterPie processes close, move any interrupted session together with its matching files out of the folder to reclaim space. Earlier closed segments remain readable. The last one may contain a partial row.
- A locked CSV protects that session while other eligible recordings can still be cleaned up. An exclusively locked index prevents the recorder from checking the budget. Close the application holding the named index and select **Retry Debug**. If active or protected data leaves too little room, recording stops with an incomplete recording warning. No automatic retry runs. Free space or close other recordings, then select **Retry Debug**. A clean capacity stop can leave an indexed session marked `incomplete`. An interrupted disk write keeps its journal for manual recovery.

#### Recorder limits and flushes

The summary worker normally records once per second. While a write stalls, producers keep adding to one live interval. One wake-up can wait behind the current snapshot. The next summary reports actual elapsed time in `interval_ms` and the number of extra timer callbacks combined in `coalesced_ticks`. A delayed timer can also produce a longer interval without extra callbacks. Scan, frame and settings totals stay in fixed-size counters. At most one dispatcher latency probe waits in the UI queue.

- Scanner names and allocation types are limited to 512 UTF-16 units each. Two reusable scanner tables hold up to 512 distinct names each, one collecting and one draining. The last 32 slots admit only failures or calls taking at least 10 ms. Oversized or excess names share a single `[other]` row per interval. Their calls, failures, totals and maximum times are preserved. The new summary field `method_name_losses` counts calls that lost their individual name. Do not add it to the scanner call count.
- Each allocation snapshot holds up to 512 types. The allocation CSV uses the `samples` field on `type_loss` rows to count ticks without retained type names. Per window, at most eight batches wait behind one writing batch. When four are queued, periodic drains merge into the bounded live table. At six, further renewals still extend the deadline but their markers are counted together. The last two slots protect an explicit flush and the terminal marker. `sample_merge` counts combined drains and `renew_loss` counts omitted renewal markers. Filter on `event=sample` for type counts.
- The worker flushes CSV buffers every five seconds of recording and on Stop. Allocation files also flush at window boundaries. Call and await `PerformanceLog.FlushAsync()` from the dispatcher before an explicit capture. Automatic segment rotation flushes its own stream. It snapshots a partial interval and waits for the file workers. Requests share a snapshot until the worker takes it. Later requests share one queued follow-up. A failed allocation file can fault an explicit flush even after profiling ends. Ordinary Debug stays active. A crash can lose about five seconds of buffered data under normal conditions, or more if timers or storage stall. Flushing does not guarantee persistence through power loss.

Up to three allocation files can be active or finishing at once. If all three writers are busy, Settings asks you to retry once a file closes. Debug continues recording while you wait.

An allocation output failure or full buffer ends that capture and shows a warning in Settings. HunterPie also tries to log the affected filename, including during shutdown. If the ordinary logger stalls, one report can be in progress and one pending. Further failures replace the pending report with the latest filename and a count of suppressed reports. Its file may be incomplete. Ordinary Debug can continue and you can start another capture.

On exit or restart, HunterPie waits up to three seconds for the summary, scanner and any allocation CSVs to close. A write failure or timeout can leave incomplete files. A failed recording cancels any queued restart. Hover over **Retry Debug** for the affected filename and error, then click to start a new recording. HunterPie also tries to record the error in `HunterPie_Log.txt`, allowing up to 100 ms extra on exit because the same drive may be unavailable.

## Tests and coverage

The test count and coverage badges update after successful Windows checks on `main`. The count includes only passing Core suite tests. Coverage measures lines exercised by the Core tests across **Core, DI, Integrations, and Platforms**. WPF checks run separately. The desktop app and native code are excluded.

See [Windows test runs](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml) for coverage summaries and downloadable Cobertura reports.

Run `pwsh -File Scripts/Test-Windows.ps1` locally with the .NET 10 SDK and the Localization submodule initialized.


## Documentation

HunterPie's official documentation can be found [here](https://docs.hunterpie.com).


## Credits

Thanks to Haato and all [HunterPie contributors](https://github.com/Haato3o/HunterPie-v2/graphs/contributors) for the original project.

## License

This fork as a whole is licensed under the [GNU General Public License, version 3 only](LICENSE) (`GPL-3.0-only`).

Upstream HunterPie code retains its [Apache License 2.0](LICENSES/Apache-2.0.txt) terms. Third-party components retain their respective licenses.
