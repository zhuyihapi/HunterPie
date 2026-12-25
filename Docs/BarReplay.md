# Full monster bar transitions (#96)

This replay isolates presentation after target selection. It sets the selected
view model directly. It does not exercise Infer, LockOn, SmartTarget, game
memory reads, network traffic, damage charts or GPU presentation.

## Reproduce

Use Windows, .NET 10, the pinned Localization submodule and a visible WPF
desktop. Keep DPI, power mode, monitor, settings and background workloads fixed.
Build the unmodified baseline in a separate checkout. Build this branch and
copy its Release test output directory twice. In the baseline copy replace
only HunterPie.UI.dll with the baseline Release assembly. This keeps the replay
driver and other dependencies identical. Use matching assembly versions.

Run the following in PowerShell 7 with the two output directories assigned
to $baseline and $candidate. Use a fresh process for each run.

```powershell
$env:HUNTERPIE_BAR_REPLAY = '1'
$env:HUNTERPIE_BAR_LISTS = 'both'
try {
    foreach ($pair in 1..3) {
        foreach ($build in 'baseline', 'candidate') {
            $folder = if ($build -eq 'baseline') { $baseline } else { $candidate }
            dotnet (Join-Path $folder 'HunterPie.UI.Tests.dll') > "$build$pair.log"
            if ($LASTEXITCODE) { throw "Replay failed" }
        }
    }
    python Scripts/bar_replay.py baseline1.log candidate1.log baseline2.log candidate2.log baseline3.log candidate3.log
} finally {
    Remove-Item Env:HUNTERPIE_BAR_REPLAY, Env:HUNTERPIE_BAR_LISTS
}
```

Use `none`, `parts` or `status` instead of `both` to isolate list costs.
The two monsters each have 16 breakable parts and 12 statuses with auto-hide
disabled. The two sets have different health and broken states. The first
full bar is cold. Then 60 steady updates and 60 warm transitions use the same
health inputs. Each warm cycle starts in compact mode and selects A, B, A,
B, A, B. The third selection is followed by a rapid return. Before the fifth
selection B leaves the roster and is added back after the callback. This
simulates the presentation decision on despawn. The usual interval is 220 ms
including processing, with a minimum 5 ms pump and 35 ms for compact mode.

## Reading the measurements

- BUILD includes view construction, window show and first compact layout.
- BAR records phase, zero-based index, selection to first WPF rendering callback
  with the expected target, visible gauge and correct current/max, UI-thread
  allocated bytes, synchronous selection assignment, forced layout and process
  GC pause. All durations use milliseconds. The selection setter can include
  roster removal. Layout includes deferred binding and template realization.
  The allocation and pause samples end when the dispatcher pump returns.
- FILL counts transitions whose animated fill still differed from current HP
  at that callback. A mismatch means the timing measures bound values only.
  Same-target HP changes continue to animate. The driver checks part and status
  contexts after the callback and fails on missing or stale data.
- WINDOW records each complete one-second window's maximum callback interval
  once, even when multiple decisions occur. The callback ending an interval
  determines its window. The first callback starts the interval clock. The
  phase clock starts before its first update. Partial trailing windows are
  omitted. The fixed buffer caps each phase at 120 seconds.
- Percentiles use nearest rank. These are dispatcher-side measurements and
  cannot establish monitor presentation time. The fixture stresses a stable
  part-type order. Varying counts and types may require new controls.

## Release results

Three alternating pairs used ec8bb5fd and this change on the same Windows desktop.
Each run used a fresh process, the same Release driver and the same optional
features disabled. Warm metrics exclude construction, cold selection and steady updates.
All times are milliseconds. The two latency columns measure the first callback
with the new bound HP. Fill misses count callbacks still showing a different HP.

| Run | >100 ms windows | Max gap | p95 | Worst | Fill misses / 60 | Mean UI MiB | Median setter | Median layout | Mean GC pause |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Baseline 1 | 13/13 | 191.81 | 176.05 | 187.45 | 60 | 21.97 | 5.41 | 126.34 | 31.52 |
| Reuse 1 | 0/12 | 42.01 | 20.02 | 24.27 | 0 | 2.69 | 3.01 | 7.32 | 1.11 |
| Baseline 2 | 13/13 | 192.43 | 175.47 | 177.30 | 60 | 22.02 | 5.37 | 122.22 | 31.39 |
| Reuse 2 | 0/12 | 49.50 | 17.74 | 21.90 | 0 | 2.68 | 3.54 | 7.65 | 1.22 |
| Baseline 3 | 13/13 | 190.51 | 171.05 | 178.84 | 60 | 22.01 | 4.94 | 121.83 | 31.71 |
| Reuse 3 | 0/12 | 59.06 | 18.38 | 20.50 | 0 | 2.69 | 3.07 | 7.89 | 1.05 |

| Run | Construction | Cold | Steady p95 | Steady max gap | Compact return p95 | Switch p95 | Despawn p95 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Baseline 1 | 584.66 | 198.26 | 1.70 | 33.46 | 172.29 | 176.05 | 182.54 |
| Reuse 1 | 610.93 | 222.10 | 2.60 | 44.80 | 21.88 | 20.02 | 17.28 |
| Baseline 2 | 552.22 | 192.37 | 2.55 | 36.97 | 175.47 | 173.74 | 177.30 |
| Reuse 2 | 534.09 | 193.82 | 2.10 | 31.46 | 21.90 | 17.50 | 17.64 |
| Baseline 3 | 534.63 | 195.14 | 2.16 | 37.38 | 168.76 | 171.46 | 169.94 |
| Reuse 3 | 508.32 | 189.79 | 1.72 | 33.75 | 20.50 | 18.38 | 17.79 |

| Run | Steady UI MiB/update | Steady windows >100 ms | Warm windows >250 ms |
|---|---:|---:|---:|
| Baseline 1 | 0.089 | 0/11 | 0/13 |
| Reuse 1 | 0.091 | 0/11 | 0/12 |
| Baseline 2 | 0.085 | 0/11 | 0/13 |
| Reuse 2 | 0.092 | 0/11 | 0/12 |
| Baseline 3 | 0.096 | 0/11 | 0/13 |
| Reuse 3 | 0.087 | 0/11 | 0/12 |

Single baseline controls used the same driver with the indicated lists populated.
These runs isolate the list workload. Their timings are not additive.

| Rows | Warm p95 | Mean UI MiB | Median layout | Mean GC pause |
|---|---:|---:|---:|---:|
| none | 5.87 | 0.24 | 0.92 | 0.00 |
| parts | 144.69 | 19.18 | 99.57 | 27.45 |
| status | 26.34 | 3.21 | 14.68 | 1.60 |

## Interpretation and limits

Recreating rows during layout was the largest cost in this fixture. With the
original list layout and per-bar presenter reuse, the median layout step fell
from 122–126 ms to 7–8 ms. A preliminary direct WrapPanel implementation nearly
doubled steady allocation. Keeping the ItemsControl layout removed that increase.
No global cache holds targets. Hiding the details clears row content and detaches
collection tracking. An actual change in part type still selects a new template.

All 39 complete baseline transition windows exceeded 100 ms. None of the 36
candidate windows did. The elapsed windows differ because the rapid return runs
after the previous callback. Neither build exceeded 250 ms in warm transitions.
The baseline fill was still animating on all 180 first callbacks. The candidate
showed the new value on all 180. Cold selection still takes 190–222 ms on the
candidate. No cold-start improvement is claimed.

The selection regression suite exercises reattachment, late events, removal,
hidden updates, type changes and release of old targets. This replay measures
the cost per decision independently of selection frequency. It does not show
how often a real hunt changes targets. Live Wilds multiplayer, real reconnects,
game frame times and the #81 CPU, scan and GC budgets still need matched hunts.
