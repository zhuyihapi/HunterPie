# HunterPie

**English** | [简体中文](README.zh-CN.md)

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows tests](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![Tests passed](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Ftests.json)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml?query=branch%3Amain)
[![Managed line coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#tests-and-coverage)

This fork of [HunterPie](https://github.com/Haato3o/HunterPie-v2), a Windows overlay for Monster Hunter, focuses on improving performance, streamlining features and components, and strengthening automated testing.

## Performance and offline changes

HunterPie skips rendering work when the overlay is hidden, reduces repeated checks during Wilds monster scans, and batches automatic settings saves.

Game detection, settings, and the overlay run locally. This build omits the automatic updater, online accounts, telemetry uploads, Discord Rich Presence and cloud save backups. Home uses game posters from the HunterPie CDN. Missing monster icons are fetched from the CDN and cached locally.

### Performance in Monster Hunter Wilds

| HunterPie metric | Earlier fork | [Performance.4](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.4) | [Performance.5](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.5) |
| --- | ---: | ---: | ---: |
| Average process CPU | 2.67% | 1.65% | 0.96% |
| Managed allocation rate | 27.05 MiB/s | 17.11 MiB/s | 6.15 MiB/s |
| Average scan time | 4.93 ms | 1.61 ms | 1.66 ms |

HunterPie tracked [five monsters in the earlier builds](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722) and [two in Performance.5](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-8032480218), with different profiling settings across runs.

#### Operation benchmarks

These Windows x64 benchmarks measure individual operations on .NET 10. The [pointer test](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7938030949) uses the [upstream implementation](https://github.com/HunterPie/HunterPie/blob/1fa919b7706624dc1a956e9e6e113183b001ce1f/HunterPie.Platforms/Windows/Memory/WindowsMemory.cs) as its baseline. The Wilds tests replay simulated game data before and after each optimization.

| Operation | Before | After | Reduction |
| --- | ---: | ---: | ---: |
| Four-hop pointer read — allocation | 1,920 B | 184 B | **90.4%** |
| Four-hop pointer read — time | 8.45 µs | 2.58 µs | **69.5%** |
| [Damage history](https://github.com/zhuyihapi/HunterPie/pull/46) — allocation per 100-entry history (4 players + 4 NPCs) | 194,117 B | 1,250 B | **99.4%** |
| [Monster parts](https://github.com/zhuyihapi/HunterPie/pull/51) (18 slots) — allocation per batch | 67,599 B | 4,008 B | **94.1%** |
| Monster parts (18 slots) — read time | 281.33 µs | 40.04 µs | **85.8%** |
| [Ailments](https://github.com/zhuyihapi/HunterPie/pull/52) (30 slots) — allocation per batch | 57,273 B | 712 B | **98.8%** |
| Ailments (30 slots) — read time | 307.89 µs | 47.35 µs | **84.6%** |

- **Monster discovery** skipped 75% of checks across 20 simulated scans of 700 repeatedly rejected candidates.
- **Settings** saved the final value after 233 rapid edits in a single disk write.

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
