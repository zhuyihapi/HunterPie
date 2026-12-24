# Damage chart replay

Follow-up to [#39](https://github.com/zhuyihapi/HunterPie/issues/39), [#2 HUD](https://github.com/zhuyihapi/HunterPie/issues/2) and [#5 GC](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7996935583). The historical eight-member recording does not establish the chart settings or the origin of process-wide byte arrays. The shipped settings enable plots and default to full history, DPS and a 10 s window when discarding is enabled. This replay explicitly exercises both choices.

## Reproduce

Use Windows, .NET 10 and Release. Run each variant in its own process. Keep the machine idle for timing comparisons.

```powershell
dotnet build Scripts/DamageChartReplay -c Release
$replay = "Scripts/DamageChartReplay/bin/Release/net10.0-windows/Replay.dll"
foreach ($variant in "legacy","bounded") {
    dotnet $replay $variant 3
    dotnet $replay $variant show
    dotnet $replay $variant handlers
}
```

[Individual results](results.csv) contain three runs for each cell. Mode 0 collapses the meter, 1 displays bars only and 2 displays bars and LiveCharts.Wpf 0.9.7. Runs reverse mode and history order on the second pass. The legacy loop reproduces the ObservablePoint, front removal and MaxBy path at 25d03c2a. The bounded loop links the production DamagePlot source. Both use the same eight synthetic cumulative damage streams divided by elapsed seconds. Each run starts at zero then advances 1,800 half-second ticks over 15 simulated minutes. Window 0 records initialization before the first forced chart update. Windows 1 through 5 each cover 360 updates. The first includes initial chart work. Compare 2 and 5 for steady state.

The harness isolates the chart using eight progress bars, a 400 by 240 DIP offscreen surface at 96 DPI and a 120 DIP chart. There is one synchronous bitmap render per tick with no wall-clock frame limiter, animations, hover or tooltips. The same layout and rendering schedule apply across cases. Update time includes synthetic acquisition, bars, series, axis and forced chart update when visible. Layout measures explicit measure, arrange and UpdateLayout. Gap measures the interval between completed renders including dispatcher drain. These are accelerated work intervals, not on-screen frame drops. Process-wide allocated bytes include WPF, layout and rendering. GC pause time uses GetTotalPauseDuration. Counts are end-of-window retained samples and points submitted for visible rendering. The separate `handlers` pass inspects delegates on retained ObservablePoint instances. Normal runs snapshot bytes, collection counts and pauses at loop exit before sorting or output and omit the pointHandlers column. Point structs have no per-point handlers. The controller tests separately check event subscriptions across quests.

## Results

**Historical GC measurement caveat.** The checked-in results.csv comes from 8302d4df. That version sampled Gen 2 and pause time after sorting and reflecting over retained points. This extra work grows with legacy history and can also affect the next window. The historical GC columns include that overhead and cannot establish chart-only collection or pause reductions. Update timing and allocated bytes were captured before inspection. Use the revised harness for fresh GC measurements.

Medians across three runs. Allocations are bytes per eight-member update. Each pair compares minutes 0-3 with 12-15.

| Mode | History | Legacy B/update | Bounded B/update |
|---|---|---:|---:|
| Hidden | 10 s | 7,140 to 7,226 | 5,844 to 5,886 |
| Bars | 10 s | 32,306 to 32,408 | 31,168 to 31,150 |
| Chart | 10 s | 183,630 to 185,159 | 164,766 to 165,952 |
| Hidden | Full | 16,484 to 108,460 | 5,447 to 6,232 |
| Bars | Full | 41,669 to 133,631 | 30,784 to 31,486 |
| Chart | Full | 1,207,543 to 10,545,723 | 834,161 to 1,168,754 |

| Visible | Update ms | Layout ms | Gen 2 (includes inspection) | GC pause ms (includes inspection) | Render gap p95 ms |
|---|---:|---:|---:|---:|---:|
| Legacy 10 s | 1.33 to 1.03 | 0.54 to 0.41 | 1 to 0 | 22 to 5 | 9.2 to 6.4 |
| Bounded 10 s | 0.94 to 1.05 | 0.42 to 0.44 | 0 to 0 | 8 to 4 | 6.4 to 6.6 |
| Legacy full | 4.67 to 50.82 | 1.01 to 5.64 | 2 to 62 | 60 to 2341 | 23.7 to 114.7 |
| Bounded full | 4.60 to 4.66 | 1.12 to 1.02 | 0 to 0 | 44 to 40 | 24.9 to 16.2 |

The rolling chart was already stable. Both retain and plot 168 points including both endpoints. Steady growth for the new chart was +0.1%, -0.1% and +0.5%, below 20%. In full mode both retain 14,408 samples. The old chart ended with 14,408 plotted points and handlers. The new one ended with 1,822 plotted points and zero point handlers. Steady allocation growth was 7.7% in full mode. Some runs overlapped other replay or build work. Treat wall times and GC as indicative. In particular bars-only layout and render gaps increased on this machine.

[First show](show.csv) separately fills the series before first layout and measures through the first bitmap render. Full-history medians were 283 ms legacy and 21 ms bounded. The first bounded run still took 116 ms. Rolling medians were both about 9 ms. This includes cold WPF initialization in the first trial.

## Attribution and trade-offs

A separate EventPipe allocation tick capture during the first two full-chart windows used the runtime GC, Stack, Jit and Loader keywords at Verbose level. Use the `profile` argument in place of the run count and inspect allocation stacks in a local trace viewer. The observed paths were as follows.

- System.Byte[] via ByteStreamGeometryContext.BezierTo, BezierSegment.SerializeData and PathGeometry.GetPathGeometryData. Total byte-array ticks fell from 6,516 to 3,046.
- PropertyChangedEventHandler via ChartValues.GetPoints, Enumerable.ToArray and LineAlgorithm.Update fell from 2,483 ticks to zero.
- PropertyChangedEventArgs still occurred via NoisyCollection.Add or its index setter (2 and 1 ticks).

These samples are statistical and specific to this replay. They cannot assign the original hunt's allocation ticks to a widget. No game, actual HUD frame cap, real party acquisition or matched live trace was available.

The fixed window keeps all in-range samples. Full mode keeps exact raw history while active, with linear storage. Above 256 points a series displays the first and latest samples plus extrema in chronological order for up to 128 groups of consecutive samples. Group size doubles as needed. This preserves peak values and timestamps but can omit intermediate slopes. Rebuilding in a batch at resolution changes costs a pass over history. Ordinary updates change only the unfinished group and endpoint. A monotonic queue supplies the exact maximum. Switching to rolling restores the exact recent samples and discards older history. Returning to full cannot recover previously discarded samples. No renderer, acquisition cadence or DPS formula changed.
