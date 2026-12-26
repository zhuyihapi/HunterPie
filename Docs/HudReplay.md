# HUD replay gates for #2

Primary local metric is p99 of individual WPF rendering gaps. Compare three warmed pairs per chart mode. Require improvement beyond the full run spread, no worse p95 dispatch path or normalized CPU beyond baseline variation, no visibility errors and exact damage totals. Preserve the live solo targets of ≤0.49% of one-second windows with gaps over 100 ms, ≤90 ms p99 of window maxima and ≤32 ms dispatcher p95. Eight-member target is <1% of windows over 100 ms. Require no regression beyond control spread for independently measured game p95/p99 and GPU. Synthetic rendering callbacks cannot establish game frame timing.

## How to reproduce

Use Windows x64, .NET 10 Release, and the standard XAML resources. The local run used the #2 HUD changes on be2121c9, Windows 11 build 26100, Core Ultra 7 155H with 22 logical processors and Intel Arc. The system reported 1920×1200 at 60 Hz and a virtual 3840×2160 at 144 Hz. Display assignment and WPF tier were not captured. No game process, independent frame limiter or allocation profiler was involved.

```powershell
dotnet build tests/HunterPie.UI.Tests -c Release
$exe = "tests/HunterPie.UI.Tests/bin/Release/net10.0-windows/HunterPie.UI.Tests.dll"
foreach ($run in 1,2,3) {
    $env:HUNTERPIE_HUD_REPLAY = "$run"
    $order = if ($run -eq 2) { 1,0 } else { 0,1 }
    foreach ($pilot in $order) {
        $env:HUNTERPIE_HUD_PROBE = "$pilot"
        dotnet $exe
        if ($LASTEXITCODE) { throw "HUD replay failed" }
    }
}
Remove-Item Env:HUNTERPIE_HUD_REPLAY, Env:HUNTERPIE_HUD_PROBE
```

[Individual runs](HudReplay.csv) compare standard binding and the instrumented pilot in separate processes. Each alternates a hidden or visible 400×240 DIP chart window alongside a 650×300 monster window. Eight production DamagePlot series receive the same cumulative inputs even while hidden. The worker changes HP every update and unlocks for one update in eight. After eight warm-ups and 550 ms idle, measure 80 updates per case, reversing chart order on pass two. The UI waits for the synthetic worker and pumps for a requested 16 ms per update. No real polling occurs. The dispatcher and layout checks perturb timing equally. The production widget topmost timer is tested separately and is outside this comparison.

The update p95 includes worker dispatch, chart work and a render-priority dispatcher barrier. Layout p95 covers remaining explicit UpdateLayout calls. Earlier work may already have performed layout. Gap percentiles use monotonic intervals between WPF rendering callbacks, split in half for early and late p95. CPU is process time divided by wall duration and logical processor count. Memory is private byte change. Allocation and pause measurements are process-wide. A preliminary standard-binding run with charts missed one visibility or value check after the first pump. The final harness counts such delays and fails if the correct state is still absent after 500 ms. All 960 measured updates matched on first check and every series retained 88 samples including warm-up.

| Chart | Binding | Gap p99 range ms | Worst gap ms | CPU % range | Allocated MiB/s |
|---|---|---:|---:|---:|---:|
| Hidden | Standard | 29.55–48.39 | 56.60 | 2.478–4.201 | 6.81–7.40 |
| Hidden | Pilot | 26.28–34.05 | 50.08 | 2.481–2.715 | 7.33–7.76 |
| Visible | Standard | 28.90–57.99 | 86.42 | 3.682–5.520 | 13.78–19.11 |
| Visible | Pilot | 34.56–39.77 | 47.73 | 3.723–4.731 | 18.38–19.59 |

Pilot sample-to-render measurements in run order, in ms, use the same monotonic clock as dispatch. Each cell includes one first show, nine rapid returns and sixty steady updates.

| Chart | First show | Rapid return p95 | Steady p95 |
|---|---|---|---|
| Hidden | 25 / 18 / 16 | 24 / 18 / 17 | 2 / 2 / 1 |
| Visible | 17 / 16 / 27 | 23 / 28 / 40 | 12 / 12 / 13 |

## Local HUD timing

Set `HUNTERPIE_HUD_PROBE=1` before launch. It enables the main health gauge pilot for the process. Clear **Profile allocations when Debug starts**, then start ordinary Debug to collect histograms and stop it before exit. Look for local HUD lines in the application log. They use the existing asynchronous best-effort history channel, so immediate exit or a blocked logger may lose a report. The recording CSV and incident formats are unchanged. With #56 and #57 installed the same listener reports total native attempts and individual start intervals. Missing read instrumentation is reported as unavailable. No scan distribution appears before a second start.

Each health pair carries a Stopwatch timestamp at the adapter health notification. Durations are cumulative from that sample to enqueue, dispatcher start, gauge property application, first LayoutUpdated notification and next visible rendering callback. These are proxies for presentation. LayoutUpdated is dispatcher-wide and may never occur before a frame. Only new work enqueues. A later sample can reuse a queued callback, in which case an earlier enqueue time is excluded. The replaced counter includes coalesced callbacks and superseded pending frames. Each histogram uses 1 ms upper bounds through 2000 ms plus overflow. Only aggregate counts and durations leave the probe.

Stage means a different numeric stage observed by the same view. A fresh view starts as FirstShow. Retarget is a repeat bind or show within 500 ms of the prior show, including a rapid return to the same target. The other visible samples are Steady. First shows can include the age of an already available sample. Neither stage IDs nor HP values are logged. Detach clears the pending pair. Damage and terminal events bypass the pilot. Gauge interpolation still runs in WPF.

## Decision and open acceptance

Keep WPF and existing XAML themes. The p99 ranges overlap and the pilot can allocate more. These results do not isolate WPF as the source of in-game stalls. Leave snapshots opt-in. Unset the probe and restart for ordinary binding. Topmost maintenance is independent and can be reverted in WidgetView alone. A Direct2D, DirectWrite and DirectComposition prototype would add another text and animation path plus device recovery, DPI and theme compatibility work. Revisit only after live profiling isolates material WPF cost. Require matched frame caps, size, animation and text quality, transparent click-through, topmost, mixed DPI, recovery and a WPF fallback.

World, Rise and Wilds remain untested live. For each game run game-only, then 15 seconds idle, attached hidden, static and multi-widget combat. Use at least three warmed alternating pairs for each isolated change. Match build, hardware, game version, scene, resolution, refresh, cap, polling, theme, widgets, render mode, and recording settings. Separate solo and eight-member Wilds. Confirm target transitions, HP, damage, expiry, detach and reconnect. Compare duration-weighted CPU, private memory trend, allocated MiB/s, GC pauses, heartbeat, completed scans/s and independent GPU and frame telemetry against the gates above. Keep first-show outliers visible alongside steady and full-window comparisons. Publish only sanitized aggregates.

## Debug tracing overhead (#97)

Run the [same Release replay](BarReplay.md) in a fresh process for each mode.
Leave `HUNTERPIE_GAP_TRACE` unset. The driver uses an isolated recorder with
allocation sampling disabled. The test-only variable below selects the saved
preference for this recorder. It does not change client settings.

```powershell
dotnet build tests/HunterPie.UI.Tests -c Release
$exe = 'tests/HunterPie.UI.Tests/bin/Release/net10.0-windows/HunterPie.UI.Tests.dll'
$env:HUNTERPIE_BAR_REPLAY = '1'
$env:HUNTERPIE_BAR_LISTS = 'both'
try {
    foreach ($pair in 1..3) {
        foreach ($mode in 'ordinary', 'trace') {
            $env:HUNTERPIE_BAR_DEBUG = $mode
            dotnet $exe > "$mode-$pair.log"
            if ($LASTEXITCODE) { throw 'Replay failed' }
        }
    }
} finally {
    Remove-Item Env:HUNTERPIE_BAR_REPLAY, Env:HUNTERPIE_BAR_LISTS, Env:HUNTERPIE_BAR_DEBUG
}
```

The DEBUG row reports elapsed seconds, process CPU normalized to all logical
processors and process allocation rate over the 60 steady and 60 switching
updates after cold selection. Read warm p95 and callback maxima with
`python Scripts/bar_replay.py ordinary-1.log trace-1.log`. The recorder receives
one synthetic scan completion per update and WPF rendering callbacks from
one visible view. Only trace mode adds a layout listener and dispatcher probes.
There are no real game reads, damage series updates or independent GPU timings.

| Pair | Mode | Seconds | CPU % | MiB/s | Warm p95 ms | Warm max gap ms |
|---|---|---:|---:|---:|---:|---:|
| 1 | Ordinary | 24.363 | 2.004 | 9.724 | 21.25 | 47.34 |
| 1 | Trace | 24.421 | 2.121 | 9.701 | 20.76 | 51.46 |
| 2 | Ordinary | 24.223 | 2.071 | 9.767 | 21.23 | 48.45 |
| 2 | Trace | 24.327 | 2.017 | 9.738 | 19.68 | 56.55 |
| 3 | Ordinary | 24.342 | 1.967 | 9.718 | 20.32 | 53.22 |
| 3 | Trace | 24.421 | 2.003 | 9.748 | 18.17 | 60.49 |

Mean CPU rose from 2.014% to 2.047% (+0.033 percentage points). Mean
allocation rate changed from 9.736 to 9.729 MiB/s. Both differences were
smaller than the run-to-run spread. The maximum warm callback gap was higher
with tracing in all three pairs. All 75 traced summary rows contained a
positive callback gap and a layout marker. These short paired runs do not
establish live multiplayer overhead. Keep traced captures separate from
ordinary HUD comparisons.
