#requires -Version 7.0
param([string]$Results = (Join-Path ([IO.Path]::GetTempPath()) "hunterpie-$([guid]::NewGuid())"))
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/TestResults.ps1"
Push-Location "$PSScriptRoot/.."
try {
    $dotnet = "$HOME\.dotnet\hunterpie10\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
    & $dotnet build src/HunterPie/HunterPie.csproj -c Release "-p:SolutionDir=$pwd\" -v:q
    if ($LASTEXITCODE) { throw 'Client build failed.' }

    $coverage = @{}
    $passed = 0
    $summary = @('### Windows test results')
    $suites = 'HunterPie.Core.Tests', 'HunterPie.DI.Tests', 'HunterPie.Integrations.Tests',
              'HunterPie.Platforms.Tests', 'HunterPie.Tests'
    foreach ($suite in $suites) {
        $out = Join-Path $Results $suite
        if (Test-Path $out) { throw "Use a fresh results directory. Already exists: $out" }
        & $dotnet test "tests/$suite" -c Release "-p:SolutionDir=$pwd\" --settings Scripts/Coverage.runsettings --collect:"XPlat Code Coverage" --results-directory $out --logger trx
        if ($LASTEXITCODE) { throw "$suite failed." }
        $count = Add-SuiteResults $out $coverage
        $summary += "- $suite passed: $count"
        $passed += $count
    }
    $assemblies = 'HunterPie.Core', 'HunterPie.DI', 'HunterPie.Integrations', 'HunterPie.Platforms'
    $summary += "- Tests passed: $passed"
    foreach ($name in $assemblies) {
        if (!$coverage[$name].Lines.Count) { throw "Missing coverage for $name" }
        $summary += "- $name lines: $((Get-CoverageTotals $coverage $name Lines).Display)"
    }
    $lines = Get-CoverageTotals $coverage $assemblies Lines
    $summary += "- lines covered: $($lines.Display)"
    $summary += "- branches covered: $((Get-CoverageTotals $coverage $assemblies Branches).Display)"
    $summary
    if ($env:GITHUB_STEP_SUMMARY) { $summary >> $env:GITHUB_STEP_SUMMARY }
    & $dotnet run --project tests/HunterPie.UI.Tests -c Release "-p:SolutionDir=$pwd\"
    $wpfExit = $LASTEXITCODE
    $wpfStatus = if ($wpfExit) { 'failed' } else { 'passed' }
    if ($env:GITHUB_STEP_SUMMARY) { "- WPF checks: $wpfStatus" >> $env:GITHUB_STEP_SUMMARY }
    if ($wpfExit) { throw 'WPF checks failed.' }
    if ($env:GITHUB_OUTPUT) {
        "passed=$passed" >> $env:GITHUB_OUTPUT
        "coverage=$($lines.Percent)" >> $env:GITHUB_OUTPUT
    }
} finally {
    Pop-Location
}
