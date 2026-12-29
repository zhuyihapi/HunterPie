# HunterPie

[English](README.md) | **简体中文**

[![CodeQL](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/codeql.yml)
[![Windows 测试](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)
[![通过的测试数](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Ftests.json)](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml?query=branch%3Amain)
[![托管代码行覆盖率](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fzhuyihapi%2FHunterPie%2Fbadges%2Fcoverage.json)](#测试与覆盖率)

HunterPie 是一款用于《怪物猎人》系列的 Windows 游戏叠加层工具。本分支基于 [HunterPie](https://github.com/Haato3o/HunterPie-v2)，主要改进性能、精简功能和组件，并加强自动化测试。

## 性能优化与离线使用

叠加层隐藏时，HunterPie 会跳过渲染。扫描《怪物猎人：荒野》中的怪物时，程序会减少重复检查。连续修改设置时，程序会合并保存操作。

游戏检测、设置管理和叠加层均在本地运行。本版本移除了自动更新、在线账号、遥测上传、Discord Rich Presence 和云端存档备份。首页仍会从 HunterPie CDN 加载游戏海报。缺失的怪物图标也会从该 CDN 下载并缓存在本地。

### 《怪物猎人：荒野》实测表现

| HunterPie 指标 | 本分支早期版本 | [Performance.4](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.4) | [Performance.5](https://github.com/zhuyihapi/HunterPie/releases/tag/v2.14.0-performance.5) |
| --- | ---: | ---: | ---: |
| 进程平均 CPU 占用率 | 2.67% | 1.65% | 0.96% |
| 托管内存分配速率 | 27.05 MiB/s | 17.11 MiB/s | 6.15 MiB/s |
| 平均扫描耗时 | 4.93 ms | 1.61 ms | 1.66 ms |

测试时，HunterPie 在[早期版本中追踪了 5 只怪物](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7994916722)，在 [Performance.5 中追踪了 2 只怪物](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-8032480218)。各次测试的性能分析设置也有差异，比较数据时请留意这些条件。

#### 单项基准测试

以下测试在 Windows x64 和 .NET 10 环境下进行。[指针读取测试](https://github.com/zhuyihapi/HunterPie/issues/5#issuecomment-7938030949)以[上游实现](https://github.com/HunterPie/HunterPie/blob/1fa919b7706624dc1a956e9e6e113183b001ce1f/HunterPie.Platforms/Windows/Memory/WindowsMemory.cs)为基准。《荒野》相关测试通过回放模拟游戏数据，对比每项优化前后的表现。

| 操作 | 优化前 | 优化后 | 降幅 |
| --- | ---: | ---: | ---: |
| 读取四级指针链的内存分配量 | 1,920 B | 184 B | **90.4%** |
| 读取四级指针链的耗时 | 8.45 µs | 2.58 µs | **69.5%** |
| [伤害历史](https://github.com/zhuyihapi/HunterPie/pull/46)每 100 条记录的内存分配量（4 名玩家和 4 名 NPC） | 194,117 B | 1,250 B | **99.4%** |
| [怪物部位](https://github.com/zhuyihapi/HunterPie/pull/51)每批内存分配量（18 个槽位） | 67,599 B | 4,008 B | **94.1%** |
| 怪物部位读取耗时（18 个槽位） | 281.33 µs | 40.04 µs | **85.8%** |
| [异常状态](https://github.com/zhuyihapi/HunterPie/pull/52)每批内存分配量（30 个槽位） | 57,273 B | 712 B | **98.8%** |
| 异常状态读取耗时（30 个槽位） | 307.89 µs | 47.35 µs | **84.6%** |

- **怪物识别**：对 700 个反复被排除的候选对象进行 20 轮模拟扫描时，程序跳过了 75% 的检查。
- **设置保存**：快速连续修改 233 次后，程序只写入一次磁盘，保存了最终值。

## 代码精简

- **在线服务**：[移除更新程序、账号和其他在线功能](https://github.com/zhuyihapi/HunterPie/pull/48)后，我们又删除了残留的 Poogie 客户端、远程通知和更新日志页面，以及过时的设置。[这次后续清理](https://github.com/zhuyihapi/HunterPie/issues/69#issuecomment-8027148269)使生产代码减少了 4,597 行（5.62%）。
- **游戏会话**：游戏退出、启动失败和客户端关闭时，程序都会执行[同一套清理流程](https://github.com/zhuyihapi/HunterPie/pull/80)，等待正在进行的扫描结束后，再释放组件、移除事件处理程序并注销热键。
- **页面导航**：侧边栏和主窗口[共用一份有序的按钮列表](https://github.com/zhuyihapi/HunterPie/pull/90)。[导航历史](https://github.com/zhuyihapi/HunterPie/pull/91)仅在嵌套编辑器打开期间保留父页面，返回时仍可继续编辑尚未保存的设置。

## 快速开始

从 [Releases](https://github.com/zhuyihapi/HunterPie/releases) 下载一个 Windows x64 ZIP 压缩包，将其解压到 Windows 临时目录以外的可写新文件夹，然后运行 `HunterPie.exe`。

- **Self-contained（独立版）** 自带运行时。不确定选哪个时，建议下载此版本。
- **Slim（精简版）** 需要安装 [.NET 10 桌面运行时（Windows x64）](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。

### 设置

两个版本都将当前 Windows 用户的设置保存在 `%LOCALAPPDATA%\HunterPie\config.json`。将 `%LOCALAPPDATA%\HunterPie` 粘贴到文件资源管理器的地址栏即可打开该目录。功能开关位于其中的 `internal` 子目录。

启动时，HunterPie 会从 `HunterPie.exe` 所在目录复制缺失的设置文件，保留原文件，并优先使用 AppData 中已有的文件。如果新版解压到了其他目录，请在首次启动前将旧版 `config.json` 复制到新版可执行文件旁，以便导入。后续升级会沿用 AppData 中的设置。性能日志和怪物图标缓存仍保存在应用程序目录中。

### 本地调试记录

日常游戏时请保持调试功能关闭。如需报告偶发问题，请在狩猎前打开 **Settings → Debug**，在问题出现时点击 **Mark incident**。HunterPie 最多会保存标记前 10 分钟和标记后 30 秒的记录。

等待保存成功的提示出现，点击 **Stop**，然后打开 **Logs → Exports**。分享前请检查本次事件文件夹中的内容。程序不会自动上传记录。

[调试记录指南与 CSV 格式](Docs/DebugRecordings.md)

## 从源码构建

应用程序及其依赖项目位于 `src/`，托管测试位于 `tests/`。请在安装了 .NET 10 SDK 的 Windows x64 环境中，从仓库根目录运行以下命令。

```powershell
git submodule update --init Localization
dotnet build src/HunterPie/HunterPie.csproj -c Release
.\Start-Offline.cmd
```

在干净的工作树中运行 `pwsh -File Scripts/Publish-Performance.ps1`，不指定标签，即可在本地的 `src/HunterPie/bin/packages/` 目录生成两个版本的 ZIP 包。可选的 C++ 项目需要 Visual Studio C++ 工具链，两个包均不包含该项目。

## 测试与覆盖率

`main` 分支的 Windows 检查通过后，页首徽章会自动更新。测试数统计 5 个 MSTest 测试套件中通过的用例，每行测试数据计为一个用例。行覆盖率合并这 5 个套件对 **Core、DI、Integrations 和 Platforms** 的覆盖结果，统计范围不包括桌面应用、UI 和原生代码。WPF 测试程序单独运行，也必须通过。

在 [Windows 测试运行记录](https://github.com/zhuyihapi/HunterPie/actions/workflows/ci.yml)中可查看测试摘要和各套件的 TRX 与 Cobertura 报告。

在 Windows x64 上安装 .NET 10 SDK 并初始化 Localization 子模块后，从仓库根目录运行 `pwsh -File Scripts/Test-Windows.ps1`。脚本使用 `tests/Windows.slnf` 统一构建一次托管项目，随后最多并行运行 3 个测试套件，分别保存结果。新增测试项目时，请将其加入该解决方案筛选文件。开发期间可用以下命令单独运行相应套件。

```powershell
dotnet test tests/HunterPie.Core.Tests -c Release
dotnet test tests/HunterPie.DI.Tests -c Release
dotnet test tests/HunterPie.Integrations.Tests -c Release
dotnet test tests/HunterPie.Platforms.Tests -c Release
dotnet test tests/HunterPie.Tests -c Release
dotnet run --project tests/HunterPie.UI.Tests -c Release
```

应用程序测试和 WPF 测试直接引用桌面项目。Integrations 套件复用应用启动时的映射器注册代码和怪物 XML 数据，使扫描器测试可以在标准 `net10.0` 环境下运行，无需加载 WPF。共享测试夹具位于 `tests/Shared`。各测试项目之间没有相互引用。


## 文档

参阅 [HunterPie 官方文档](https://docs.hunterpie.com)。


## 致谢

感谢 Haato 和所有 [HunterPie 贡献者](https://github.com/Haato3o/HunterPie-v2/graphs/contributors)开发了原始项目。

## 许可证

本分支整体采用 [GNU 通用公共许可证第 3 版（仅限此版本）](LICENSE)（`GPL-3.0-only`）。

上游 HunterPie 代码保留其 [Apache 许可证 2.0](LICENSES/Apache-2.0.txt) 条款。第三方组件各自沿用原有许可证。
