# HunterPie

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows tests](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![Tests passed](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Ftests.json)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml?query=branch%3Amain)
[![Managed line coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#tests-and-coverage)

This fork of [HunterPie](https://github.com/Haato3o/HunterPie-v2), a Windows overlay for Monster Hunter, focuses on improving performance, streamlining features and components, and strengthening automated testing.

## Performance and offline changes

HunterPie skips rendering work when the overlay is hidden, reduces repeated checks during Wilds monster scans, and batches automatic settings saves.

Game detection, settings, and the overlay run locally. This build omits the automatic updater, online accounts, telemetry uploads, Discord Rich Presence and cloud save backups. Home uses game posters from the HunterPie CDN. Missing monster icons are fetched from the CDN and cached locally.

### Performance in Monster Hunter Wilds

#### [Performance.5](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.5) — Omega hunt

In [one live session](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-8032480218), HunterPie tracked two monsters in compact mode with allocation profiling on for most of the hunt.

| Party slots | Duration | Average process CPU | Managed allocation rate | Average scan time | Seconds with an overlay update gap >100 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 (solo) | 215 s | 0.95% | 5.11 MiB/s | 1.33 ms | 0 (0%) |
| 4 | 489 s | 0.97% | 6.61 MiB/s | 1.80 ms | 42 (8.59%) |

Average CPU stayed below 1% in both windows. [Multiplayer overlay delays](https://github.com/zhuyihapi/HunterPie/issues/81) remain under investigation. The different monster counts and profiling settings prevent a direct comparison with the earlier hunts below.

#### Earlier five-monster hunts

These [live recordings](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722) compare two builds of this fork while tracking five monsters.

| HunterPie metric | Earlier fork | [Performance.4](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.4) |
| --- | ---: | ---: |
| Average process CPU | 2.67% | 1.65% |
| Managed allocation rate | 27.05 MiB/s | 17.11 MiB/s |
| Average scan time | 4.93 ms | 1.61 ms |

The hunts followed different routes, and only the earlier recording used allocation profiling. These figures describe the two sessions. We haven't measured game FPS gains or run a matched comparison against upstream HunterPie.

#### Individual operations

[Windows x64 benchmarks on .NET 10](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7938030949) also measured individual operations. The pointer read baseline used the same [WindowsMemory.cs](https://github.com/HunterPie/HunterPie/blob/1fa919b7706624dc1a956e9e6e113183b001ce1f/HunterPie.Platforms/Windows/Memory/WindowsMemory.cs) as the upstream revision this fork started from.

| Test | Result |
| --- | --- |
| Median allocation per four-hop pointer read | 1,920 → 184 bytes (90.4% less) |
| Median time per four-hop pointer read | 8.45 → 2.58 µs (69.5% reduction) |
| Wilds monster discovery across 20 simulated scans of 700 repeatedly rejected candidates | 3,500 of 14,000 possible checks (75% fewer) |
| 233 rapid settings edits | 1 disk write, preserving the final value |

## Codebase simplification

- **Online services.** After [removing the updater, accounts and other online features](https://github.com/zhuyihapi/HunterPie/pull/48), we deleted the remaining Poogie client, remote notification and patch notes screens, and obsolete settings. That [follow-up cleanup](https://github.com/zhuyihapi/HunterPie/issues/69#issuecomment-8027148269) reduced production source by 4,597 lines (5.62%).
- **Game sessions.** Game exit, startup failure and client shutdown share [one cleanup path](https://github.com/zhuyihapi/HunterPie/pull/80) that waits for active scans to finish before releasing widgets, event handlers and hotkeys.
- **Navigation.** The sidebar and main window [share one ordered list of buttons](https://github.com/zhuyihapi/HunterPie/pull/90). [Navigation history](https://github.com/zhuyihapi/HunterPie/pull/91) keeps the parent page only while a nested editor is open, so returning preserves unsaved settings.

## Getting started

Download one Windows x64 ZIP from [Releases](https://github.com/zhuyihapi/HunterPie/releases), extract it to a new writable folder outside Windows Temp and run `HunterPie.exe`.

- **Self-contained** includes the runtime. Choose this if you're unsure.
- **Slim** requires the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

### Settings

Both Windows builds use `%LOCALAPPDATA%\HunterPie\config.json` for the current Windows user. Paste `%LOCALAPPDATA%\HunterPie` into File Explorer to open the folder. Feature flags live in its `internal` subfolder.

On startup HunterPie copies missing settings from the folder containing `HunterPie.exe`. Existing AppData files take priority and the old files stay in place. If you extract the new build to a different folder, copy your old `config.json` next to the new executable before first launch to import it. Later upgrades reuse the AppData copy. Performance logs and cached monster icons stay in the application folder.

### Local Debug recordings

Leave Debug off for normal play. To report an intermittent problem, select **Settings → Debug** before the hunt, then **Mark incident** when it happens. HunterPie saves up to 10 minutes before the marker and 30 seconds after it.

Wait for the saved message, select **Stop**, then open **Logs → Exports**. Review the incident folder before sharing it. Nothing uploads automatically.

[Recording guide and CSV formats](Docs/DebugRecordings.md)

## Building from source

Production projects are under `src/` and managed tests under `tests/`. Run these commands from the repository root on Windows x64 with the .NET 10 SDK.

```powershell
git submodule update --init Localization
dotnet build src/HunterPie/HunterPie.csproj -c Release
.\Start-Offline.cmd
```

From a clean checkout, `pwsh -File Scripts/Publish-Performance.ps1` with no tag builds both ZIP variants locally in `src/HunterPie/bin/packages/`. The optional C++ project requires the Visual Studio C++ toolchain and is excluded from these packages.

## Tests and coverage

The badges update after successful Windows checks on `main`. The test count includes passing MSTest cases across five suites, counting each data row once. Line coverage combines hits across those suites for **Core, DI, Integrations and Platforms**. The desktop app, UI and native code are outside the coverage denominator. The WPF executable runs separately and must also pass.

See [Windows test runs](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml) for summaries and per-suite TRX and Cobertura reports.

With the .NET 10 SDK on Windows x64 and the Localization submodule initialized, run `pwsh -File Scripts/Test-Windows.ps1` from the repository root. The script builds the managed projects once using `tests/Windows.slnf`, then runs up to three suites concurrently with separate results directories. Include new test projects in the filter. To run one suite during development, pick the corresponding command.

```powershell
dotnet test tests/HunterPie.Core.Tests -c Release
dotnet test tests/HunterPie.DI.Tests -c Release
dotnet test tests/HunterPie.Integrations.Tests -c Release
dotnet test tests/HunterPie.Platforms.Tests -c Release
dotnet test tests/HunterPie.Tests -c Release
dotnet run --project tests/HunterPie.UI.Tests -c Release
```

Application and WPF tests reference the desktop project directly. The Integrations suite shares the startup mapper registration source and monster XML so scanner tests can target plain `net10.0` without loading WPF. Shared fixtures live under `tests/Shared`. No test project references another test project.


## Documentation

HunterPie's official documentation can be found [here](https://docs.hunterpie.com).


## Credits

Thanks to Haato and all [HunterPie contributors](https://github.com/Haato3o/HunterPie-v2/graphs/contributors) for the original project.

## License

This fork as a whole is licensed under the [GNU General Public License, version 3 only](LICENSE) (`GPL-3.0-only`).

Upstream HunterPie code retains its [Apache License 2.0](LICENSES/Apache-2.0.txt) terms. Third-party components retain their respective licenses.
