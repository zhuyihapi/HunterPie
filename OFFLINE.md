# HunterPie Offline

This fork opens Settings on launch. The sidebar also offers the console and themes. Local configuration, the overlay, game detection and local native IPC remain available.

General HTTP requests return an unsuccessful response without a transport. Startup and shutdown skip remote configuration, updates, account setup and crash uploads. Discord activity publishing is disabled. Existing account and integration types remain for compatibility. Cloud backups and hunt uploads do not run. There is no replacement automatic local save backup. Keep separate copies of your saves.

The client reads existing monster icons from `Assets/Monsters/Icons` under the executable directory. Missing monster icons are the only network exception. On demand the client tries the official HunterPie CDN over HTTPS, with redirects disabled, at most three downloads at a time, and a five-second HTTP timeout. Successful downloads are cached on disk. Failures leave the fallback in place with a one-minute retry cooldown. The CDN sees the requested game and monster ID. Use a separate installation directory from upstream. Steam and games launched by the user may have their own network activity.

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
