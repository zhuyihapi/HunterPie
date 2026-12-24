# Merge Coverlet JSON because Cobertura percentages cannot identify which branch paths ran.
# Keep method identity for lines to match Coverlet's original totals for overloaded methods.
function Assert-SuiteCoverage($Report, $Directory) {
    $suite = Split-Path $Directory -Leaf
    # The desktop assembly is excluded from coverage. Its migration tests exercise Core.
    $module = if ($suite -eq 'HunterPie.Tests') { 'HunterPie.Core.dll' }
              else { $suite -replace '[.]Tests$', '.dll' }

    # Check this payload before mutating the union. Zero hits still count as coverable.
    foreach ($file in $Report[$module].Values) {
        foreach ($class in $file.Values) {
            foreach ($method in $class.Values) {
                if ($method.Lines -is [System.Collections.IDictionary] -and $method.Lines.Count -gt 0) { return }
            }
        }
    }
    throw "No coverable lines for $module in $Directory"
}

function Add-SuiteResults($Directory, $Coverage) {
    $trx = @(Get-ChildItem $Directory -File -Filter *.trx)
    if ($trx.Count -ne 1) { throw "Expected one TRX in $Directory" }
    [xml]$run = Get-Content $trx[0].FullName -Raw
    $cases = $run.SelectNodes("//*[local-name()='UnitTestResult' and not(*[local-name()='InnerResults'])]")
    if (!$cases.Count -or $cases.Where({ $_.outcome -ne 'Passed' }).Count) {
        throw "Empty suite or non-passing test in $Directory"
    }

    # The TRX attachment directory contains a second copy of the collector output.
    $reports = @(Get-ChildItem $Directory -Depth 1 -File -Filter coverage.json)
    if ($reports.Count -ne 1) { throw "Expected one coverage report in $Directory" }
    $json = Get-Content $reports[0].FullName -Raw | ConvertFrom-Json -AsHashtable
    if (!$json.Count) { throw "Empty coverage report in $Directory" }
    Assert-SuiteCoverage $json $Directory
    $xml = Join-Path $reports[0].DirectoryName 'coverage.cobertura.xml'
    if (!(Test-Path -LiteralPath $xml -PathType Leaf) -or !(Get-Item -LiteralPath $xml).Length) {
        throw "Missing or empty Cobertura report in $Directory"
    }
    foreach ($module in $json.Keys) {
        $name = [IO.Path]::GetFileNameWithoutExtension($module)
        if (!$Coverage.ContainsKey($name)) {
            $Coverage[$name] = @{ Lines = [hashtable]::new([StringComparer]::Ordinal)
                                  Branches = [hashtable]::new([StringComparer]::Ordinal) }
        }
        $totals = $Coverage[$name]
        foreach ($file in $json[$module].GetEnumerator()) {
            foreach ($class in $file.Value.GetEnumerator()) {
                foreach ($method in $class.Value.GetEnumerator()) {
                    $id = "$($file.Key)|$($class.Key)|$($method.Key)"
                    foreach ($line in $method.Value.Lines.GetEnumerator()) {
                        $key = "$id|$($line.Key)"
                        $totals.Lines[$key] = $totals.Lines[$key] -or $line.Value -gt 0
                    }
                    foreach ($branch in $method.Value.Branches) {
                        $key = "$id|$($branch.Line)|$($branch.Offset)|$($branch.Path)|$($branch.Ordinal)"
                        $totals.Branches[$key] = $totals.Branches[$key] -or $branch.Hits -gt 0
                    }
                }
            }
        }
    }
    return $cases.Count
}

function Get-CoverageTotals($Coverage, [string[]]$Assemblies, $Metric) {
    $hits = $total = 0
    foreach ($name in $Assemblies) {
        $entries = $Coverage[$name][$Metric]
        $total += $entries.Count
        foreach ($covered in $entries.Values) { if ($covered) { $hits++ } }
    }
    if (!$total) { throw "Missing $Metric coverage for $Assemblies" }
    $percent = (100.0 * $hits / $total).ToString('F1', [cultureinfo]::InvariantCulture)
    return @{ Percent = $percent; Display = "$hits/$total ($percent%)" }
}
