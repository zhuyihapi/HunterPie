# Wilds performance windows

Use the [#5 reference](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722) at 02617e60 and the [eight-member workload](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7996935583) separately. Clear **Profile allocations when Debug starts** and record an ordinary Debug session per warmed Release run. Alternate at least three runs of each build with matched hardware, route, duration, monster and party counts, polling, visible widgets, chart history, DPI, cap and recording settings. Start a fresh recording after warm-up. Verify the final completion marker in the [recording index](DebugRecordings.md) and keep all segments together.

Run from the checkout with Python 3.14 or later. Python 3.14 is the minimum version for validation. Earlier versions are outside the test scope. Pass the first summary CSV for each run of **one build and one route**. Repeat with the other build. The offline tool prints JSON locally, with runs in argument order and minimum, median and maximum for comparable scalar fields. Check durations and coverage before comparing spreads.

```powershell
python Scripts/wilds_windows.py five runA.csv runB.csv runC.csv
python Scripts/wilds_windows.py eight runD.csv runE.csv runF.csv
python Scripts/wilds_windows.py five attribution.csv --profile 1
python -B -m unittest Scripts.tests.test_wilds_windows
```

- **five** selects the longest uninterrupted Wilds stretch with five monsters and one party slot. Match its duration between runs. Targets are CPU below 1.8%, allocation below 12 MiB/s and scan mean below 3 ms.
- **eight** selects one tracked monster and eight slots. It needs at least 900 seconds in one stretch and reports the first five three-minute blocks. Targets are CPU below 1.8%, allocation below 15 MiB/s overall and 18 MiB/s in the last block, less than 20% growth from first to last, scans below 2.5 ms, GC pause below 5 ms/s, fewer than 20 Gen 2 collections and under 1% of observed one-second windows with a gap over 100 ms.
- **Profile** uses a separate recording. Enable allocation capture for ten minutes with stable counts. Pass the numbered capture with `--profile`. Use the reported duration to check coverage. Counts rank process-wide allocation ticks by runtime type at drain time. Merged batches can include samples from outside a boundary. Ticks cannot establish allocated bytes or call-site attribution. Inspect type names before sharing. Ordinary mode rejects sessions with allocation files. For [#27](https://github.com/zhuyihapi/HunterPie/issues/27), measure Debug-off controls externally.

## Reading the results

CPU is time weighted, scan means are weighted by scan count and allocation and GC pause totals use elapsed seconds. The tail proxy is the p95 of **interval maxima**. Within a continuous stretch each interval begins at the preceding raw summary end, even across file rotation, three-minute boundaries or an excluded HUD interval. The first row, a clock rollback or a discrepancy over 100 ms starts a new stretch using the recorded duration to estimate its start. Weighting still uses the recorded durations. Three-minute blocks use the nearest whole interval boundary within 1.1 seconds. Check the reported durations. This avoids splitting discrete collections across blocks.

Only uncoalesced 900–1100 ms intervals with recorded frames enter the HUD denominator. Check excluded counts and missing values before drawing conclusions. Where a usable events stream exists, the tool compares successive BarVisible states for the same stage epoch and entity. First observations are excluded. It counts eligible windows containing a change and how many also had a gap over 100 ms. Each segment accepts legacy `utc` or current `utc_v2` event headers. Compact candidate rows are skipped. Events use their first observation time in the interval (start, end], retaining all seven fractional digits of recorder timestamps (100 ns ticks). Missing events or a loss marker disable that comparison. Co-occurrence does not establish causality or actual pixel visibility. Investigate individual stalls under [#2](https://github.com/zhuyihapi/HunterPie/issues/2).

Separately check damage totals, break resets, severing, status expiry, spawn, despawn, reconnect and HUD responsiveness. Edit one widget configuration at a time, verify no more than three writes per second and compare the persisted final value after clean exit. The summary counts process-wide writes, so concurrent edits cannot verify a per-file limit. Smoke-test World and Rise for the earlier shared read change. Consider background cadence experiments only after matched captures show a remaining need. Keep active combat, multi-target hits and damage events at full cadence.

Raw recordings stay local. Share reviewed aggregate results with relative windows and anonymous run labels only.
