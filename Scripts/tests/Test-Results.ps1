#requires -Version 7.0
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../TestResults.ps1"

function Expect-Failure($Folder, $Message, $Coverage = @{}) {
    try { Add-SuiteResults $Folder $Coverage }
    catch {
        if ($_.Exception.Message -like "$Message*") { return }
        throw
    }
    throw "Expected failure: $Message"
}

$folder = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    $suite = $folder.CreateSubdirectory('HunterPie.Integrations.Tests').FullName
    $trx = Join-Path $suite 'suite.trx'
    $json = Join-Path $suite 'coverage.json'
    Expect-Failure $suite 'Expected one TRX'
    '<TestRun />' | Set-Content $trx
    Expect-Failure $suite 'Empty suite'
    '<TestRun><UnitTestResult outcome="Failed"/></TestRun>' | Set-Content $trx
    Expect-Failure $suite 'Empty suite'
    '<TestRun><UnitTestResult outcome="Passed"><InnerResults><UnitTestResult outcome="Passed"/></InnerResults></UnitTestResult></TestRun>' | Set-Content $trx
    Expect-Failure $suite 'Expected one coverage report'
    $coverage = @{}
    $xml = Join-Path $suite 'coverage.cobertura.xml'
    '{"HunterPie.Integrations.dll":{"File.cs":{"Example":{"Run":{"Lines":{"10":0},"Branches":[]}}}}}' | Set-Content $json
    Expect-Failure $suite 'Missing or empty Cobertura'
    '<coverage />' | Set-Content $xml
    if ((Add-SuiteResults $suite $coverage) -ne 1) { throw 'Rejected zero hits' }

    # A previous suite already supplied this module. Neither empty nor unrelated data is valid.
    '{"HunterPie.Integrations.dll":{}}' | Set-Content $json
    Expect-Failure $suite 'No coverable lines' $coverage
    '{"HunterPie.Core.dll":{"File.cs":{"Example":{"Run":{"Lines":{"10":1}}}}}}' | Set-Content $json
    Expect-Failure $suite 'No coverable lines' $coverage
    if ($coverage.Count -ne 1) { throw 'Rejected suite changed the union' }

    foreach ($hit in 0, 1, 0) {
        $method = @{
            Lines = @{ '10' = $hit; '11' = 0 }
            Branches = @(
                @{ Line = 10; Offset = 5; Path = 0; Ordinal = 0; Hits = $hit }
                @{ Line = 10; Offset = 5; Path = 1; Ordinal = 1; Hits = 1 - $hit }
            )
        }
        @{ 'HunterPie.Integrations.dll' = @{ 'File.cs' = @{ Example = @{ Run = $method } } } } |
            ConvertTo-Json -Depth 10 | Set-Content $json
        if ((Add-SuiteResults $suite $coverage) -ne 1) { throw 'Double counted TRX rows' }
    }
    if ((Get-CoverageTotals $coverage HunterPie.Integrations Lines).Percent -ne '50.0') { throw 'Incorrect line union' }
    if ((Get-CoverageTotals $coverage HunterPie.Integrations Branches).Percent -ne '100.0') { throw 'Incorrect branch union' }
    'PASS Windows report checks'
} finally {
    $folder.Delete($true)
}
