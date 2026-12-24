#requires -Version 7.0
# With no tag, build both archives locally. Supply a new tag to publish a prerelease.
param(
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+-performance\.[0-9]+$')]
    [string]$Tag,
    [string]$Changes
)
$Repo = Split-Path -Parent $PSScriptRoot
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $Repo
try {
    if ($Tag -and (git branch --show-current) -ne 'performance') { throw 'Check out performance first.' }
    if (git status --porcelain) { throw 'Commit pending changes first.' }
    $sha = git rev-parse HEAD
    $id = $sha.Substring(0,8)
    git submodule update --init Localization
    if ($LASTEXITCODE) { throw 'Localization checkout failed.' }
    if ($Tag) { & "$PSScriptRoot/Test-Windows.ps1" }
    $dotnet = "$HOME\.dotnet\hunterpie10\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet='dotnet' }
    $root = Join-Path $pwd "src\HunterPie\bin\packages\$id-$([guid]::NewGuid().ToString('N'))"
    $assets = @()
    $download = 'https://dotnet.microsoft.com/en-us/download/dotnet/10.0'
    foreach ($variant in 'slim', 'self-contained') {
        $standalone = $variant -eq 'self-contained'
        $name = "HunterPie-performance-$id-win-x64-$variant"
        $stage = Join-Path $root $variant
        $zip = Join-Path $root "$name.zip"
        New-Item -ItemType Directory -Path $stage | Out-Null
        & $dotnet publish src/HunterPie/HunterPie.csproj -c Release -r win-x64 --self-contained ($standalone.ToString().ToLowerInvariant()) "-p:SourceRevisionId=$sha" -p:UseAppHost=true "-p:SolutionDir=$pwd\" -p:DebugType=None -p:DebugSymbols=false -o $stage
        if ($LASTEXITCODE) { throw 'dotnet publish failed.' }
        $testFiles = Get-ChildItem $stage -File -Recurse | Where-Object Name -Match '^(HunterPie(\.\w+)?\.Tests\.|testhost\.|Microsoft\.(VisualStudio\.TestPlatform|TestPlatform)\.|coverlet\.)'
        if ($testFiles) { throw "Test dependencies found in $variant package." }
        $languages = New-Item -ItemType Directory "$stage\Languages" -Force
        Copy-Item Localization/localization/*.xml -Destination $languages.FullName
        foreach ($file in 'HunterPie.exe','HunterPie.dll','HunterPie.runtimeconfig.json','HunterPie.deps.json','Languages\en-us.xml','Languages\zh-cn.xml','Game\Rise\Data\MonsterData.xml','Address','Assets','Themes') {
            if (!(Test-Path "$stage\$file")) { throw "Missing $file" }
        }
        foreach ($file in 'coreclr.dll','hostfxr.dll','hostpolicy.dll','PresentationFramework.dll','System.Private.CoreLib.dll') {
            if ((Test-Path "$stage\$file") -ne $standalone) { throw "Unexpected runtime layout for $variant ($file)" }
        }
        foreach ($file in 'config.json','internal','PerformanceLogs','HunterPie_Log.txt','Backups','Assets\Monsters\Icons') {
            if (Test-Path "$stage\$file") { throw "Unexpected user data: $file" }
        }
        Copy-Item LICENSE -Destination $stage
        $licenses = New-Item -ItemType Directory "$stage\Licenses"
        Copy-Item LICENSES/*.txt -Destination $licenses.FullName
        Copy-Item Localization/LICENSE "$licenses\Localization.txt"
        $nuget = (Get-Content src/HunterPie/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys | Select-Object -First 1
        if ($standalone) {
            $runtime = (Get-Content "$stage\HunterPie.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
            foreach ($pack in 'microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64') {
                Get-ChildItem "$nuget\$pack\$runtime" -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)' | ForEach-Object { Copy-Item $_.FullName "$licenses\$pack-$($_.Name)" }
            }
            $requirements = ".NET Desktop $runtime included."
        } else {
            $options = (Get-Content "$stage\HunterPie.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
            $desktop = $options.frameworks | Where-Object name -eq 'Microsoft.WindowsDesktop.App'
            if ($options.includedFrameworks -or $desktop.version -notlike '10.*') { throw 'Unexpected runtime requirements.' }
            # Resolve Desktop first so a machine missing both frameworks is sent to the WPF runtime.
            $configPath = "$stage\HunterPie.runtimeconfig.json"
            $config = Get-Content $configPath -Raw | ConvertFrom-Json
            $config.runtimeOptions.frameworks = @($desktop) + @($options.frameworks | Where-Object name -ne 'Microsoft.WindowsDesktop.App')
            $config | ConvertTo-Json -Depth 32 | Set-Content $configPath -Encoding utf8NoBOM
            "[InternetShortcut]`r`nURL=$download" | Set-Content "$stage\Download .NET 10 Desktop Runtime (Windows x64).url" -Encoding ascii
            $requirements = @"
Requires Microsoft .NET 10 Desktop Runtime (Windows x64). HunterPie.exe checks for it on startup.
If prompted, install the latest 10.0.x Desktop Runtime for Windows x64, then reopen HunterPie.exe.
Manual download: $download (Run apps > .NET Desktop Runtime > Windows x64)
首次启动如提示缺少运行时，请下载并安装 .NET 10 桌面运行时（Windows x64），再打开 HunterPie.exe。
"@
        }
        Copy-Item "$nuget\newtonsoft.json\13.0.1\LICENSE.md" "$licenses\Newtonsoft.Json.md"
        Invoke-WebRequest 'https://raw.githubusercontent.com/Live-Charts/Live-Charts/master/LICENSE.TXT' -OutFile "$licenses\LiveCharts.txt" -TimeoutSec 20 -MaximumRetryCount 2
        $version = (Get-Item "$stage\HunterPie.exe").VersionInfo.FileVersion
        @"
HunterPie Performance $version ($id) - Windows x64
Unofficial fork: https://github.com/zhuyihapi/HunterPie/tree/$sha
Changes: local performance capture, settings cache, UI and scan optimizations.
Extract the complete archive to a NEW writable folder outside Temp, then run HunterPie.exe.
$requirements
Settings are shared across builds in %LOCALAPPDATA%\HunterPie. Existing settings there take priority.
To import a legacy config.json, place it next to HunterPie.exe before the first launch.
No optional C++ module. Some World/Rise damage statistics may be unavailable.
Cloud services are disabled. Missing monster icons can be fetched from the upstream CDN.
Use Debug / Stop / Logs to record local performance samples.
"@ | Set-Content "$stage\README-performance.txt"
        if ((git rev-parse HEAD) -ne $sha) { throw 'HEAD changed while building.' }
        [System.IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip)
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
        "$hash  $name.zip" | Set-Content "$zip.sha256" -Encoding ascii
        Write-Output "Commit $sha"
        Write-Output "Package $zip"
        Write-Output "SHA256 $hash"
        $assets += @($zip, "$zip.sha256")
    }

    if ($Tag) {
        $repository = 'zhuyihapi/HunterPie'
        $remote = gh api "repos/$repository/branches/performance" --jq '.commit.sha'
        if ($LASTEXITCODE -or $remote -ne $sha) { throw 'Push the tested performance commit before publishing.' }
        $notes = @"
$Changes

## Windows x64 downloads

Choose one ZIP from Assets. Both builds use commit $sha.

- **slim.zip** requires [.NET 10 Desktop Runtime for Windows x64]($download). HunterPie.exe checks at launch.
- **self-contained.zip** includes the runtime. No separate .NET installation is needed.

Extract the entire archive to a new writable directory outside Temp and run HunterPie.exe. Each ZIP has a matching SHA-256 file.
The optional C++ module is disabled. Some World and Rise damage statistics may be unavailable.
"@
        gh release create $Tag @assets --repo $repository --target $sha --prerelease --title "HunterPie Performance $Tag (Windows x64)" --notes $notes
        if ($LASTEXITCODE) { throw 'GitHub prerelease failed.' }
    }
} finally {
    Pop-Location
}
