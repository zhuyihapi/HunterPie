# HunterPie

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows tests](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![Core suite line coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#tests-and-coverage)

## Performance and offline changes

This fork of [HunterPie](https://github.com/Haato3o/HunterPie-v2) skips rendering work when the overlay is hidden, reduces repeated checks during Wilds monster scans, and batches automatic settings saves.

[Windows x64 tests on .NET 10](https://github.com/zhuyihapi/HunterPie/issues/5) measured individual operations, not in-game FPS.

| Test | Result |
| --- | --- |
| Median allocation per four-hop pointer read | 1,920 → 184 bytes (90.4% less) |
| Median time per four-hop pointer read | 8.45 → 2.58 µs (69.5% reduction) |
| Wilds monster discovery across 20 simulated scans of 700 repeatedly rejected candidates | 3,500 of 14,000 possible checks (75% fewer) |
| 233 rapid settings edits | 1 disk write, preserving the final value |

Game detection, settings, and the overlay run locally. Updates, accounts, telemetry uploads, Discord activity, and automatic save backups are disabled. The only network requests fetch missing monster icons from the HunterPie CDN and cache them locally.


### Requirements

- [.NET Desktop Runtime 10.0](https://dotnet.microsoft.com/en-us/download/dotnet/thank-you/runtime-desktop-10.0.3-windows-x64-installer)


## Tests and coverage

The coverage badge updates after successful Windows checks on `main`. It measures lines exercised by the Core tests across **Core, DI, Integrations, and Platforms**. WPF checks run separately. The desktop app and native code are excluded.

See [Windows test runs](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml) for coverage summaries and downloadable Cobertura reports.

Run `pwsh -File Scripts/Test-Windows.ps1` locally with the .NET 10 SDK and the Localization submodule initialized.

## Releases

Pushing a tag such as `v2.14.0-performance.1` runs the Windows checks, builds both x64 packages, verifies their SHA-256 checksums, and publishes a [prerelease](https://github.com/zhuyihapi/HunterPie/releases). Running the [release workflow](https://github.com/zhuyihapi/HunterPie/actions/workflows/release.yml) manually only tests and packages the build.

## Documentation

HunterPie's official documentation can be found [here](https://docs.hunterpie.com).


## Credits

Thanks to Haato and all [HunterPie contributors](https://github.com/Haato3o/HunterPie-v2/graphs/contributors) for the original project. See the [license](LICENSE).
