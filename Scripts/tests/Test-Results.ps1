#requires -Version 7.0
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../TestResults.ps1"

function Expect-Failure($Folder, $Message) {
    try { Add-SuiteResults $Folder @{} }
    catch {
        if ($_.Exception.Message -like "$Message*") { return }
        throw
    }
    throw "Expected failure: $Message"
}

$folder = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    $trx = Join-Path $folder.FullName 'suite.trx'
    $json = Join-Path $folder.FullName 'coverage.json'
    Expect-Failure $folder.FullName 'Expected one TRX'
    '<TestRun />' | Set-Content $trx
    Expect-Failure $folder.FullName 'Empty suite'
    '<TestRun><UnitTestResult outcome="Failed"/></TestRun>' | Set-Content $trx
    Expect-Failure $folder.FullName 'Empty suite'
    '<TestRun><UnitTestResult outcome="Passed"><InnerResults><UnitTestResult outcome="Passed"/></InnerResults></UnitTestResult></TestRun>' | Set-Content $trx
    Expect-Failure $folder.FullName 'Expected one coverage report'
    $coverage = @{}
    foreach ($hit in 0, 1, 0) {
        $method = @{
            Lines = @{ '10' = $hit; '11' = 0 }
            Branches = @(
                @{ Line = 10; Offset = 5; Path = 0; Ordinal = 0; Hits = $hit }
                @{ Line = 10; Offset = 5; Path = 1; Ordinal = 1; Hits = 1 - $hit }
            )
        }
        @{ 'Sample.dll' = @{ 'File.cs' = @{ Example = @{ Run = $method } } } } |
            ConvertTo-Json -Depth 10 | Set-Content $json
        if ((Add-SuiteResults $folder.FullName $coverage) -ne 1) { throw 'Double counted TRX rows' }
    }
    if ((Get-CoverageTotals $coverage Sample Lines).Percent -ne '50.0') { throw 'Incorrect line union' }
    if ((Get-CoverageTotals $coverage Sample Branches).Percent -ne '100.0') { throw 'Incorrect branch union' }
    'PASS Windows report checks'
} finally {
    $folder.Delete($true)
}
