# HunterPie

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows tests](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![Tests passed](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Ftests.json)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml?query=branch%3Amain)
[![Core suite line coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#tests-and-coverage)

This fork of [HunterPie](https://github.com/Haato3o/HunterPie-v2), a Windows overlay for Monster Hunter, focuses on improving performance, streamlining features and components, and strengthening automated testing.

## Performance and offline changes

HunterPie skips rendering work when the overlay is hidden, reduces repeated checks during Wilds monster scans, and batches automatic settings saves.

Game detection, settings, and the overlay run locally. Updates, accounts, telemetry uploads, Discord activity, and automatic save backups are disabled. The only network requests fetch missing monster icons from the HunterPie CDN and cache them locally.

### Performance in Monster Hunter Wilds

These live recordings measure HunterPie's resource use while Wilds was running.

| Recording | Monsters tracked | Duration | Average CPU | Managed allocation rate | Average scan time |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Performance.1 era](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.1) · Dec 21 | Unknown | 5m 53s | 2.25% | 16.57 MiB/s | 4.15 ms |
| [Before Performance.2](https://github.com/zhuyihapi/HunterPie/issues/5) · Dec 22 | 5 | 10m 00s | 2.67% | 27.05 MiB/s | 4.93 ms |
| [Performance.4](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722) · Dec 23 | 5 | 19m 21s | 1.65% | 17.11 MiB/s | 1.61 ms |

The Dec 21, 2026 log covers 6,440 scans and omits the build ID and monster count. The two five-monster runs followed different routes, and only the Dec 22 run used allocation profiling. These samples cannot establish game FPS gains or a speedup over upstream HunterPie.

[Windows x64 benchmarks on .NET 10](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7938030949) also measured individual operations. The pointer read baseline used the same [WindowsMemory.cs](https://github.com/HunterPie/HunterPie/blob/1fa919b7706624dc1a956e9e6e113183b001ce1f/HunterPie.Platforms/Windows/Memory/WindowsMemory.cs) as the upstream revision this fork started from.

| Test | Result |
| --- | --- |
| Median allocation per four-hop pointer read | 1,920 → 184 bytes (90.4% less) |
| Median time per four-hop pointer read | 8.45 → 2.58 µs (69.5% reduction) |
| Wilds monster discovery across 20 simulated scans of 700 repeatedly rejected candidates | 3,500 of 14,000 possible checks (75% fewer) |
| 233 rapid settings edits | 1 disk write, preserving the final value |

## Getting started

Download one Windows x64 ZIP from [Releases](https://github.com/zhuyihapi/HunterPie/releases), extract it to a new writable folder outside Windows Temp and run `HunterPie.exe`.

- **Self-contained** includes the runtime. Choose this if you're unsure.
- **Slim** requires the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

### Settings

Both Windows builds use `%LOCALAPPDATA%\HunterPie\config.json` for the current Windows user. Paste `%LOCALAPPDATA%\HunterPie` into File Explorer to open the folder. Feature flags and local account settings live in its `internal` subfolder.

On startup HunterPie copies missing settings from the folder containing `HunterPie.exe`. Existing AppData files take priority and the old files stay in place. If you extract the new build to a different folder, copy your old `config.json` next to the new executable before first launch to import it. Later upgrades reuse the AppData copy. Performance logs and cached monster icons stay in the application folder.

### Local Debug recordings

Leave Debug off for normal play. To report an intermittent problem, select **Settings → Debug** before the hunt, then **Mark incident** when it happens. HunterPie saves up to 10 minutes before the marker and 30 seconds after it.

Wait for the saved message, select **Stop**, then open **Logs → Exports**. Review the incident folder before sharing it. Nothing uploads automatically.

[Recording guide and CSV formats](Docs/DebugRecordings.md)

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
