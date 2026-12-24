#requires -Version 7.0
param([string]$Results = (Join-Path ([IO.Path]::GetTempPath()) "hunterpie-$([guid]::NewGuid())"))
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/TestResults.ps1"
Push-Location "$PSScriptRoot/.."
try {
    $dotnet = "$HOME\.dotnet\hunterpie10\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
    # Build the managed graph once, including the client via its test references.
    $filter = 'tests/Windows.slnf'
    $projects = (Get-Content $filter -Raw | ConvertFrom-Json).solution.projects
    $suites = @($projects | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
    $wpf = 'HunterPie.UI.Tests'
    $expected = @(Get-ChildItem tests/HunterPie*.Tests/*.csproj | Select-Object -ExpandProperty BaseName)
    if ($wpf -notin $suites -or (Compare-Object $expected $suites)) {
        throw 'Keep tests/Windows.slnf in sync with the test projects.'
    }
    foreach ($suite in $suites) {
        $out = Join-Path $Results $suite
        if (Test-Path $out) { throw "Use a fresh results directory. Already exists: $out" }
        New-Item -ItemType Directory -Path $out -Force | Out-Null
    }
    & $dotnet build $filter -c Release -v:q
    if ($LASTEXITCODE) { throw 'Windows build failed.' }

    # Start the long WPF runner first. Each worker owns its output, never the shared coverage map.
    $runs = $suites | ForEach-Object -Parallel {
        $ErrorActionPreference = 'Stop'
        $exe = $using:dotnet
        $out = Join-Path $using:Results $_
        $log = Join-Path $out 'runner.log'
        if ($_ -eq $using:wpf) {
            & $exe run --project "tests/$_" -c Release --no-build --no-restore *> $log
        } else {
            & $exe test "tests/$_" -c Release --no-build --no-restore --settings Scripts/Coverage.runsettings --collect:"XPlat Code Coverage" --results-directory $out --logger trx *> $log
        }
        [pscustomobject]@{ Suite = $_; ExitCode = $LASTEXITCODE }
    } -ThrottleLimit 3

    $failed = @()
    foreach ($suite in $suites) {
        $log = Join-Path $Results "$suite/runner.log"
        if (Test-Path $log) { Get-Content $log }
        $result = @($runs | Where-Object Suite -eq $suite)
        if ($result.Count -ne 1 -or $result[0].ExitCode -ne 0) { $failed += $suite }
    }
    $wpfStatus = if ($wpf -in $failed) { 'failed' } else { 'passed' }
    if ($env:GITHUB_STEP_SUMMARY) { "- WPF checks: $wpfStatus" >> $env:GITHUB_STEP_SUMMARY }
    if ($failed) { throw "Failed or missing runners: $($failed -join ', ')" }

    $coverage = @{}
    $passed = 0
    $summary = @('### Windows test results')
    foreach ($suite in $suites) {
        if ($suite -eq $wpf) { continue }
        $out = Join-Path $Results $suite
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
    if ($env:GITHUB_OUTPUT) {
        "passed=$passed" >> $env:GITHUB_OUTPUT
        "coverage=$($lines.Percent)" >> $env:GITHUB_OUTPUT
    }
} finally {
    Pop-Location
}
