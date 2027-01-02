<#
.SYNOPSIS
  Run the test projects with minimal output: a pass/fail summary line per run plus the failing tests' messages.
  Build warnings (hundreds of nullable/obsolete warnings) are hidden, which keeps the output small for humans and agents.

.DESCRIPTION
  Without -Filter, the unit and UI tests run in batches of test classes, one testhost each: memory builds up in
  testhost over a run (rendered slides; many GB for a whole suite) and is only given back when it exits.

.EXAMPLES
  tools\test.ps1                                   # Rendering.Tests, Tests, then UiTests
  tools\test.ps1 -Project UiTests -Filter ThemePicker
  tools\test.ps1 -Project UiTests -NoBuild -Repeat 10    # flake hunting: build once, run 10 times
#>
param(
    [ValidateSet('Tests', 'UiTests', 'RenderingTests', 'All')][string]$Project = 'All',
    [string]$Filter,
    [int]$Repeat = 1,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
$projects = switch ($Project) { 'Tests' { @('HandsLiftedApp.Tests') } 'UiTests' { @('HandsLiftedApp.UiTests') } 'RenderingTests' { @('HandsLiftedApp.Rendering.Tests') } default { @('HandsLiftedApp.Rendering.Tests', 'HandsLiftedApp.Tests', 'HandsLiftedApp.UiTests') } }

# Whole test classes, at most this many test methods per batch (UI tests use far more memory each).
$maxTestsPerBatch = @{ 'HandsLiftedApp.Tests' = 150; 'HandsLiftedApp.UiTests' = 20 }
function Get-TestBatchFilters([string]$dir, [int]$max) {
    $batches = @(); $batch = @(); $count = 0
    $files = Get-ChildItem $dir -Filter *.cs -File -Recurse | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
    foreach ($file in $files | Sort-Object FullName) {
        $text = Get-Content $file.FullName -Raw
        $tests = [regex]::Matches($text, '\[(TestMethod|DataTestMethod)\b').Count
        if ($tests -eq 0) { continue }
        $names = [regex]::Matches($text, '\[TestClass(?:\(\))?\]\s*(?:\[[^\]]*\][^\n]*\n\s*)*public\s+(?:sealed\s+|partial\s+)*class\s+(\w+)') | ForEach-Object { $_.Groups[1].Value }
        if (!$names) { throw "No test class found in $($file.Name): it would be left out of the run." }
        if ($batch -and $count + $tests -gt $max) {
            $batches += $batch -join '|'; $batch = @(); $count = 0
        }
        $batch += $names | ForEach-Object { "FullyQualifiedName~.$_." }
        $count += $tests
    }
    if ($batch) { $batches += $batch -join '|' }
    return $batches
}

$failed = $false
foreach ($p in $projects) {
    $filters = @(if ($Filter) { @("FullyQualifiedName~$Filter") }
               elseif ($maxTestsPerBatch.ContainsKey($p)) { @(Get-TestBatchFilters "$repo\$p" $maxTestsPerBatch[$p]) }
               else { @('') })
    foreach ($i in 1..$Repeat) {
      foreach ($b in 0..($filters.Count - 1)) {
        $args = @('test', "$repo\$p", '--nologo', '-v', 'q', '-clp:ErrorsOnly', '--logger', 'console;verbosity=minimal')
        if ($NoBuild -or $i -gt 1 -or $b -gt 0) { $args += '--no-build' }
        if ($filters[$b]) { $args += @('--filter', $filters[$b]) }

        $out = & dotnet @args 2>&1 | ForEach-Object { "$_" }
        $exit = $LASTEXITCODE
        $label = if ($Repeat -gt 1) { "$p [run $i/$Repeat]" } else { $p }
        if ($filters.Count -gt 1) { $label += " [batch $($b + 1)/$($filters.Count)]" }

        $summary = $out | Where-Object { $_ -match '^(Passed|Failed)!' }
        if ($summary) { Write-Host "$label : $summary" } else { Write-Host "$label : no test summary (no matching tests, or a build error)" }

        if ($exit -ne 0) {
            $failed = $true
            # A crashed testhost still prints "Passed!" for the tests that got to run.
            $out | Where-Object { $_ -match 'test run was aborted|GB of memory' } | ForEach-Object { Write-Host $_ }
            # Failing tests with their message, and any compiler errors; everything else is dropped.
            for ($n = 0; $n -lt $out.Count; $n++) {
                if ($out[$n] -match '^\s+Failed ' -or $out[$n] -match ': error ') {
                    $out[$n..([Math]::Min($n + 6, $out.Count - 1))] | ForEach-Object { Write-Host $_ }
                }
            }
        }
      }
    }
}
if ($failed) { exit 1 }
