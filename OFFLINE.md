# HunterPie Offline

This fork opens Settings on launch. The sidebar also offers the console and themes. Local configuration, the overlay, game detection and local native IPC remain available.

General HTTP requests return an unsuccessful response without a transport. Startup and shutdown skip remote configuration, updates, account setup and crash uploads. Discord activity publishing is disabled. Existing account and integration types remain for compatibility. Cloud backups and hunt uploads do not run. There is no replacement automatic local save backup. Keep separate copies of your saves.

The client reads existing monster icons from `Assets/Monsters/Icons` under the executable directory. Missing monster icons are the only network exception. On demand the client tries the official HunterPie CDN over HTTPS, with redirects disabled, at most three downloads at a time, and a five-second HTTP timeout. Successful downloads are cached on disk. Failures leave the fallback in place with a one-minute retry cooldown. The CDN sees the requested game and monster ID. Use a separate installation directory from upstream. Steam and games launched by the user may have their own network activity.

## 性能记录

1. 启动后，在设置页搜索框右侧点 **Debug**。按钮显示 **● Stop** 时正在记录。切换页面或最小化后会继续记录，每次启动默认关闭。
2. 先保持空闲 15 秒，然后在设置页切换分类、搜索和滚动。进入游戏后再记录一次完整战斗。记下卡顿发生的大致时间和当时的操作。
3. 点 **Stop**，再点 **Logs** 打开程序目录下的 `PerformanceLogs`。每次开启会新建三份 CSV，分析时请保留同一前缀的全部文件，按 utc 对齐。采样间隔约一秒，最后一行可能不足一秒。文件名使用本地时间，表内时间为 UTC，北京时间需加 8 小时。
4. 对比两种渲染方式时，在渲染设置中分别选 Hardware 和 Software，每次修改后重启，尽量复现相同场景。新配置选择 Hardware，由 WPF 决定是否使用硬件加速。旧配置保留已有设置。

日志只写入本地，不自动上传。内容包括时间、游戏类型、渲染设置和 HunterPie 进程性能数据，不记录角色名、聊天、搜索词或游戏内存内容。

| 指标 | 读法 |
| --- | --- |
| `render_mode` / `wpf_tier` | Default 允许 WPF 使用硬件，SoftwareOnly 强制软件。Tier 是能力等级，无法说明实际 GPU 占用。 |
| `interval_ms` / `cpu_pct` | 实际采样间隔和按逻辑核心数归一化的进程 CPU 占用。 |
| `working_set_mib` / `private_mib` | 工作集和进程专用内存，单位 MiB。 |
| `allocated_mib` / `gc_pause_ms` | 采样期间的托管分配量与 GC 暂停总时长。 |
| `ui_delay_max_ms` | 主界面后台优先级 100 ms 心跳的最大超时量。持续阻塞可能跨行，不能直接推算游戏 FPS。 |
| `scan_count` / `scan_avg_ms` / `scan_max_ms` | 本段成功完成的扫描轮数、平均和最长耗时，不含轮询休眠。无扫描时记 0。 |
| `settings_hits` / `settings_misses` / `settings_max_ms` | 设置分类模型缓存命中和构建次数、单次获取最长耗时。只计模型获取，未包含后续布局绘制。 |
| `monster_count` / `party_size` | 采样时的怪物数和队伍人数，未连接时为 -1。 |
| `gc0` / `gc1` / `gc2` / `config_writes` | 各代 GC 次数和成功写入配置的次数，均为区间增量。 |
| `dispatcher_ms` | UI 输入优先级任务的排队时间，无新结果为 -1。 |
| `overlay_intervals` / `overlay_avg_ms` / `overlay_max_ms` | 可见覆盖层的 WPF 渲染间隔数量、均值和最大值。同一帧只计一次，隐藏后恢复可能产生长间隔。 |

另外两份文件用于定位主表里的峰值。诊断本身会增加开销，请在相同记录条件下对比。

- `.scans.csv` 按方法汇总调用次数、返回未完成任务的次数、失败次数和耗时。耗时包含等待，不同方法可能重叠。`sync_alloc_bytes` 仅统计方法正常返回任务前在当前线程分配的字节，不含之后的异步工作。
- `.allocations.csv` 按托管类型汇总 HunterPie 进程的 GC 分配采样次数，包含异步工作和诊断本身。样本量不能换算为精确字节数或归因到具体方法。

## Build and check on Windows

Use the .NET 10 SDK and PowerShell from the repository root. The first restore and submodule checkout require internet access.

```powershell
git submodule update --init Localization
if (Test-Path "$HOME\.dotnet\hunterpie10\dotnet.exe") {
    $env:DOTNET_ROOT = "$HOME\.dotnet\hunterpie10"
    $env:Path = "$env:DOTNET_ROOT;$env:Path"
}
dotnet build HunterPie/HunterPie.csproj -c Release "-p:SolutionDir=$pwd\"
dotnet test HunterPie.Core.Tests -c Release
dotnet run --project HunterPie.UI.Tests -c Release
```

Run `Start-Offline.cmd` after building. It uses the user-local SDK when present. Otherwise install .NET 10 Desktop Runtime. The WPF checks use synthetic rows and a dispatcher. They measure container creation and check wheel behavior, not game performance.

## Windows x64 prereleases

Run `pwsh -File Scripts/Publish-Performance.ps1` on a clean performance branch to build both ZIPs and their SHA-256 files under `HunterPie/bin/packages`. The slim build checks for .NET 10 Desktop Runtime x64 at startup. The self-contained build includes it.

To publish both builds together, push the tested commit to performance first and pass `-Tag vX.Y.Z-performance.N -Changes "English release notes"` with a new numeric version. Publishing uses GitHub CLI and targets zhuyihapi/HunterPie. Omitting the tag keeps both packages local.
