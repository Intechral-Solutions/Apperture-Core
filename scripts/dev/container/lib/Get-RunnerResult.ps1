#Requires -Version 7.2
<#
.SYNOPSIS
    Reads result files for scripts/dev/container/runner.sh, inside a disposable container with no network.
.DESCRIPTION
    -Trx       Summarises the TRX files of one test step with the rules of scripts/ci/test.ps1: every file readable, with
               whole-number counters and run outcome Completed; every executed test passed; result records agree with
               the counters; at least one test executed. Verdict: pass, fail, no-tests, invalid, incomplete or no-results.
    -Honesty   Summarises the report of scripts/dev/Test-SqlExecutionHonesty.ps1.
    -Check     Checks an attempt's evidence: required files present, every JSON file parses, SHA256SUMS matches.
    Writes a JSON file (where asked) and a key=value file that the runner reads. Exits 0 when it wrote its output.
#>
[CmdletBinding()]
param(
    [switch]$Trx, [string]$ResultsDirectory, [string[]]$ExpectedAssemblies = @(), [switch]$RequireEveryFileSelected,
    [switch]$Honesty, [string]$ReportFile,
    [switch]$Check, [string]$AttemptDirectory, [string[]]$Required = @(),
    [string]$OutJson, [Parameter(Mandatory)][string]$OutKv
)
$ErrorActionPreference = 'Stop'

function Write-Kv([System.Collections.Specialized.OrderedDictionary]$Values) {
    $lines = foreach ($k in $Values.Keys) { '{0}={1}' -f $k, (($Values[$k] -as [string]) -replace '[\r\n=]', ' ') }
    Set-Content -LiteralPath $OutKv -Value $lines -Encoding utf8NoBOM
}
function Get-Count([System.Xml.XmlElement]$Element, [string]$Name, [switch]$Optional) {
    if (-not $Element.HasAttribute($Name)) { if ($Optional) { return 0 }; throw "counter '$Name' is missing" }
    $n = 0
    if (-not [int]::TryParse($Element.GetAttribute($Name), [Globalization.NumberStyles]::None, [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) {
        throw "counter '$Name' is not a whole number"
    }
    $n
}

if ($Trx) {
    $files = @(); $problems = [System.Collections.Generic.List[string]]::new()
    $t = [ordered]@{ total = 0; executed = 0; passed = 0; failed = 0; skipped = 0; errors = 0 }
    $skippedNames = [System.Collections.Generic.List[string]]::new(); $failedNames = [System.Collections.Generic.List[string]]::new()
    $assemblies = [System.Collections.Generic.List[string]]::new(); $emptyFiles = 0; $notPassing = 0; $notCompleted = 0
    $trxFiles = if (Test-Path -LiteralPath $ResultsDirectory) { @(Get-ChildItem -LiteralPath $ResultsDirectory -Recurse -Filter *.trx -File | Sort-Object FullName) } else { @() }
    foreach ($f in $trxFiles) {
        $entry = [ordered]@{ file = [IO.Path]::GetRelativePath($ResultsDirectory, $f.FullName); sha256 = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
        try {
            $doc = [System.Xml.XmlDocument]::new(); $doc.XmlResolver = $null; $doc.Load($f.FullName)
            $counters = @($doc.GetElementsByTagName('Counters')); if ($counters.Count -ne 1) { throw 'no single Counters element' }
            $c = $counters[0]
            $summary = @($doc.GetElementsByTagName('ResultSummary'))
            $outcome = if ($summary.Count -eq 1) { $summary[0].GetAttribute('outcome') } else { '' }
            $total = Get-Count $c total; $executed = Get-Count $c executed; $passed = Get-Count $c passed; $failed = Get-Count $c failed
            $errored = (Get-Count $c error) + (Get-Count $c timeout) + (Get-Count $c aborted)
            $unsettled = 0; foreach ($n in 'inconclusive', 'passedButRunAborted', 'notRunnable', 'disconnected', 'warning', 'pending', 'inProgress', 'completed') { $unsettled += Get-Count $c $n -Optional }
            $records = @($doc.GetElementsByTagName('UnitTestResult'))
            $recPassed = @($records | Where-Object { $_.GetAttribute('outcome') -eq 'Passed' }).Count
            $recSkipped = @($records | Where-Object { $_.GetAttribute('outcome') -eq 'NotExecuted' })
            $recFailed = @($records | Where-Object { $_.GetAttribute('outcome') -notin 'Passed', 'NotExecuted' })
            foreach ($r in $recSkipped) { $skippedNames.Add($r.GetAttribute('testName')) }
            foreach ($r in $recFailed) { $failedNames.Add($r.GetAttribute('testName')) }
            $method = @($doc.GetElementsByTagName('TestMethod'))
            $asm = if ($method.Count -gt 0) { [IO.Path]::GetFileNameWithoutExtension(($method[0].GetAttribute('codeBase') -replace '^.*[\\/]', '')) } else { '' }
            if ($asm) { $assemblies.Add($asm) }
            $entry.assembly = $asm; $entry.outcome = $outcome; $entry.total = $total; $entry.executed = $executed; $entry.passed = $passed; $entry.failed = $failed
            $t.total += $total; $t.executed += $executed; $t.passed += $passed; $t.failed += $failed; $t.skipped += ($total - $executed); $t.errors += $errored + $unsettled
            if ($executed -ne $passed) { $notPassing++ }
            if ($outcome -ne 'Completed') { $notCompleted++ }
            if ($recPassed -ne $passed -or $recSkipped.Count -ne ($total - $executed) -or $records.Count -ne ($recPassed + $recSkipped.Count + $recFailed.Count) -or
                ($recFailed.Count -gt 0 -and $executed -eq $passed)) { $problems.Add("$($entry.file): result records do not match the counters") }
            if ($total -eq 0) { $emptyFiles++ }
        } catch { $problems.Add("$($entry.file): unreadable ($($_.Exception.Message))") }
        $files += $entry
    }
    $missing = @($ExpectedAssemblies | Where-Object { $_ } | ForEach-Object { $_ -split ',' } | Where-Object { $a = $_; -not ($assemblies | Where-Object { $_ -ieq $a }) })
    if ($missing.Count -gt 0) { $problems.Add("no result file for: $($missing -join ', ')") }
    if ($RequireEveryFileSelected -and $emptyFiles -gt 0) { $problems.Add("$emptyFiles result file(s) selected no test: part of the suite never ran") }
    $verdict = if ($trxFiles.Count -eq 0) { 'no-results' }
        elseif ($t.failed -gt 0 -or $t.errors -gt 0 -or $notPassing -gt 0) { 'fail' }
        elseif ($problems.Count -gt 0) { if ($missing.Count -gt 0 -or $emptyFiles -gt 0) { 'incomplete' } else { 'invalid' } }
        elseif ($t.executed -eq 0) { 'no-tests' }
        elseif ($notCompleted -gt 0) { 'invalid' }
        else { 'pass' }
    if ($notCompleted -gt 0 -and $verdict -eq 'invalid') { $problems.Add("$notCompleted result file(s) did not record run outcome Completed") }
    $reason = if ($trxFiles.Count -eq 0) { 'no TRX result file was written' } else { $problems -join '; ' }
    $result = [ordered]@{ schema = 'apperture-dev-runner/trx-summary/v1'; verdict = $verdict; reasons = @($problems); files = $files } + $t +
        [ordered]@{ assemblies = @($assemblies); skippedTests = @($skippedNames | Sort-Object); failedTests = @($failedNames | Sort-Object) }
    if ($OutJson) { $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $OutJson -Encoding utf8NoBOM }
    Write-Kv ([ordered]@{ verdict = $verdict; files = $trxFiles.Count } + $t + [ordered]@{ reason = $reason })
    exit 0
}

if ($Honesty) {
    $r = Get-Content -LiteralPath $ReportFile -Raw | ConvertFrom-Json
    $v = [ordered]@{ verdict = $r.verdict; authoritative = ([string]$r.authoritative).ToLowerInvariant(); exitCode = $r.exitCode; discovered = $r.discovered
        executed = $r.executed; passed = $r.passed; allowListEntries = $r.allowListEntries; violations = @($r.violations).Count
        head = $r.provenance.repositoryHeadFull; tree = $r.provenance.repositoryTree; buildMode = $r.provenance.buildMode
        reportSha256 = (Get-FileHash -LiteralPath $ReportFile -Algorithm SHA256).Hash.ToLowerInvariant() }
    if ($OutJson) { [ordered]@{ schema = 'apperture-dev-runner/honesty/v1' } + $v | ConvertTo-Json | Set-Content -LiteralPath $OutJson -Encoding utf8NoBOM }
    Write-Kv $v
    exit 0
}

if ($Check) {
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($rel in ($Required | ForEach-Object { $_ -split ',' } | Where-Object { $_ })) {
        if (-not (Test-Path -LiteralPath (Join-Path $AttemptDirectory $rel) -PathType Leaf)) { $problems.Add("missing $rel") }
    }
    foreach ($j in Get-ChildItem -LiteralPath (Join-Path $AttemptDirectory 'evidence') -Filter *.json -File) {
        try { $null = Get-Content -LiteralPath $j.FullName -Raw | ConvertFrom-Json -AsHashtable } catch { $problems.Add("invalid JSON evidence/$($j.Name)") }
    }
    $sums = Join-Path $AttemptDirectory 'evidence/SHA256SUMS'
    if (-not (Test-Path -LiteralPath $sums)) { $problems.Add('missing evidence/SHA256SUMS') }
    else {
        foreach ($line in Get-Content -LiteralPath $sums) {
            if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { $problems.Add('malformed SHA256SUMS line'); continue }
            $p = Join-Path $AttemptDirectory $Matches[2]
            if ($Matches[2] -like 'evidence/check.kv') { continue }
            if (-not (Test-Path -LiteralPath $p)) { $problems.Add("listed file missing: $($Matches[2])") }
            elseif ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() -ne $Matches[1]) { $problems.Add("checksum differs: $($Matches[2])") }
        }
    }
    Write-Kv ([ordered]@{ status = $(if ($problems.Count -eq 0) { 'ok' } else { 'bad' }); problems = ($problems -join '; ') })
    exit 0
}
throw 'Use -Trx, -Honesty or -Check.'
