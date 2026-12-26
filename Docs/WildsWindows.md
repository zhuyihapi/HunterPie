# Wilds performance windows

Use the [#5 reference](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722) at 02617e60 and the [eight-member workload](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7996935583) separately. Clear **Trace HUD update gaps** and **Profile allocations when Debug starts** and record an ordinary Debug session per warmed Release run. Alternate at least three runs of each build with matched hardware, route, duration, monster and party counts, polling, visible widgets, chart history, DPI, cap and recording settings. Start a fresh recording after warm-up. Verify the final completion marker in the [recording index](DebugRecordings.md) and keep all segments together.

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

## Four-member HUD investigation (#81)

Use `python Scripts/wilds_windows.py four A.csv B.csv C.csv` for the longest
continuous four-member, two-monster span per run. Record steady combat separately
from first show, stage changes and reconnect. Match the settings above. Keep
the 15-minute eight-member stress route separate. The script cannot infer combat
from party size. Reject runs that mix phases before comparing builds.

The sorted pairs in `overlay_max_ms_counts` give each maximum in milliseconds
and its frequency. Percentiles use nearest rank over eligible one-second windows.
Check both <1% strictly above 100 ms and p99 <=90 ms, together with CPU <1.8%,
mean scan <2.5 ms, pause <5 ms/s and the #5 allocation gates. Empty samples
have null percentiles. These are WPF rendering-time intervals, not game frames.

For a separate diagnostic run, enable **Client → Development → Trace HUD update gaps**
before starting Debug. Follow the [capture checklist](DebugRecordings.md#hud-capture-checklist).
The environment override `HUNTERPIE_GAP_TRACE=1` also enables tracing.
Check that it is absent before ordinary runs.
Keep allocation profiling off throughout. Ending a profile leaves allocation
files behind and the four-member analysis rejects the entire session. Start a
fresh recording with the switch off if profiling started. Each traced summary adds
one snapshot for the longest monotonic callback interval (`callback_max_ms`).
The other six fields are milliseconds from the same recording-local stopwatch
origin. Subtract the gap from `callback_end_ms` to locate its start. Compare
the latest completed scan, Input probe enqueue/start, WPF LayoutUpdated and
damage series calculation at that callback. A missing marker is -1. Ignore
all markers when the gap is zero. A pending probe is reused across scans,
so its enqueue can precede the latest scan. This adds at most one outstanding
probe beyond the ordinary once-per-summary probe. Events between snapshots
can be overwritten. LayoutUpdated is dispatcher-wide and series calculation
precedes painting. Neither measures GPU completion. Compare independent game
and overlay presentation captures with a game-only control where available.
Keep raw traces local.

### Evidence so far

The profiled febbcbbc four-member span from #81 has 489 eligible windows.
42 exceeded 100 ms, 17 with zero recorded GC pause. The p50, p90, p95, p99
and maximum were 49.16, 99.16, 116.95, 167.52 and 196.63 ms. This mixed-mode
observation is excluded from ordinary build comparisons.

Three short Debug HUD replays with eight synthetic streams alternated chart
order. Worst callback gaps in ms were 25.51/20.64/27.16 with the chart hidden
and 23.84/27.67/23.94 shown. Allocations rose from 7.13–7.72 to 20.65–21.11
MiB/s. All streams retained totals and history. No long gap reproduced.
This fixture forces chart updates and does not simulate a multiplayer hunt.
The full meter visibility matrix, expanded bars, sustained live comparisons,
presentation timing and reconnect under load remain unverified. No rendering
change or performance gain is claimed.
