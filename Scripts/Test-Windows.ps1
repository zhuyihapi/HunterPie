#requires -Version 7.0
param([string]$Results = (Join-Path ([IO.Path]::GetTempPath()) "hunterpie-$([guid]::NewGuid())"))
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
try {
    $dotnet = "$HOME\.dotnet\hunterpie10\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
    & $dotnet build HunterPie/HunterPie.csproj -c Release "-p:SolutionDir=$pwd\" -v:q
    if ($LASTEXITCODE) { throw 'Client build failed.' }
    & $dotnet test HunterPie.Core.Tests -c Release --collect:"XPlat Code Coverage" --results-directory $Results --logger trx
    if ($LASTEXITCODE) { throw 'Core tests failed.' }
    $trx = @(Get-ChildItem $Results -Recurse -Filter *.trx)
    if ($trx.Count -ne 1 -or [int]([xml](Get-Content $trx[0].FullName -Raw)).TestRun.ResultSummary.Counters.executed -lt 1) {
        throw 'Expected one Core test run with executed tests.'
    }
    $reports = @(Get-ChildItem $Results -Depth 1 -Filter coverage.cobertura.xml)
    if ($reports.Count -ne 1) { throw 'Expected one coverage report.' }
    $data = ([xml](Get-Content $reports[0].FullName -Raw)).coverage
    $summary = @(
        '### Core suite coverage'
        $data.packages.package.name -join ', '
        foreach ($metric in 'lines', 'branches') {
            $hits = [int]$data."$metric-covered"
            $total = [int]$data."$metric-valid"
            $percent = [math]::Round(100 * $hits / $total, 1)
            "- $metric covered: $hits/$total ($percent%)"
        }
    )
    $summary
    if ($env:GITHUB_STEP_SUMMARY) { $summary >> $env:GITHUB_STEP_SUMMARY }
    & $dotnet run --project HunterPie.UI.Tests -c Release
    if ($LASTEXITCODE) { throw 'WPF checks failed.' }
    if ($env:GITHUB_OUTPUT) {
        $rate = 100.0 * [int]$data.'lines-covered' / [int]$data.'lines-valid'
        if ($rate -lt 0 -or $rate -gt 100) { throw 'Invalid line coverage.' }
        'coverage=' + $rate.ToString('F1', [cultureinfo]::InvariantCulture) >> $env:GITHUB_OUTPUT
    }
} finally {
    Pop-Location
}
