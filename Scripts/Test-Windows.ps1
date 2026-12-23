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
    if ($trx.Count -ne 1) { throw 'Expected one Core test report.' }
    [xml]$run = Get-Content $trx[0].FullName -Raw
    # Some TRX loggers count both a data-driven test and each row. Count only leaf results.
    $passed = $run.SelectNodes("//*[local-name()='UnitTestResult' and @outcome='Passed' and not(*[local-name()='InnerResults'])]").Count
    if ($passed -lt 1) { throw 'No passing Core tests found in the TRX report.' }
    $reports = @(Get-ChildItem $Results -Depth 1 -Filter coverage.cobertura.xml)
    if ($reports.Count -ne 1) { throw 'Expected one coverage report.' }
    $data = ([xml](Get-Content $reports[0].FullName -Raw)).coverage
    $summary = @(
        '### Core suite results'
        $data.packages.package.name -join ', '
        "- Tests passed: $passed"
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
        "passed=$passed" >> $env:GITHUB_OUTPUT
        'coverage=' + $rate.ToString('F1', [cultureinfo]::InvariantCulture) >> $env:GITHUB_OUTPUT
    }
} finally {
    Pop-Location
}
