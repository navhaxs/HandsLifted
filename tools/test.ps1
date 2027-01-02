<#
.SYNOPSIS
  Run the test projects with minimal output: a pass/fail summary line per run plus the failing tests' messages.
  Build warnings (hundreds of nullable/obsolete warnings) are hidden, which keeps the output small for humans and agents.

.DESCRIPTION
  Without -Filter, the unit and UI tests run in batches of test classes, one testhost each: memory builds up in
  testhost over a run (rendered slides; many GB for a whole suite) and is only given back when it exits.

  The projects are built once, then the batches run side by side, -Parallel at a time. Results print in a fixed order.
  If a timing-sensitive test fails only when run this way, -Parallel 1 runs them one at a time.

.EXAMPLES
  tools\test.ps1                                   # Rendering.Tests, Tests, then UiTests
  tools\test.ps1 -Project UiTests -Filter ThemePicker
  tools\test.ps1 -Project UiTests -NoBuild -Repeat 10    # flake hunting: build once, run 10 times
  tools\test.ps1 -Parallel 1                              # one testhost at a time
#>
param(
    [ValidateSet('Tests', 'UiTests', 'RenderingTests', 'All')][string]$Project = 'All',
    [string]$Filter,
    [int]$Repeat = 1,
    [int]$Parallel = [Math]::Max(1, [Math]::Min(4, [int]([Environment]::ProcessorCount / 2))),
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
$projects = switch ($Project) { 'Tests' { @('HandsLiftedApp.Tests') } 'UiTests' { @('HandsLiftedApp.UiTests') } 'RenderingTests' { @('HandsLiftedApp.Rendering.Tests') } default { @('HandsLiftedApp.Rendering.Tests', 'HandsLiftedApp.Tests', 'HandsLiftedApp.UiTests') } }

# Whole test classes, at most this many test methods per batch (UI tests use far more memory each).
$maxTestsPerBatch = @{ 'HandsLiftedApp.Tests' = 200; 'HandsLiftedApp.UiTests' = 20 }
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

$work = Join-Path ([IO.Path]::GetTempPath()) "HandsLiftedTestRun-$PID"
New-Item -ItemType Directory -Force $work | Out-Null

# One build for everything, projects side by side: `dotnet test` on each project in turn would build each on its own.
# DefaultTargets matters: without it MSBuild runs the first target only (Restore), and the tests run stale binaries.
if (!$NoBuild) {
    $traversal = Join-Path $work 'build.proj'
    $items = ($projects | ForEach-Object { "$repo\$_\$_.csproj" }) -join ';'
    Set-Content $traversal -Encoding utf8 "<Project DefaultTargets=`"Build`"><ItemGroup><P Include=`"$items`" /></ItemGroup><Target Name=`"Restore`"><MSBuild Projects=`"@(P)`" Targets=`"Restore`" /></Target><Target Name=`"Build`"><MSBuild Projects=`"@(P)`" BuildInParallel=`"true`" /></Target></Project>"
    $out = & dotnet build $traversal --nologo -v q '-clp:ErrorsOnly' 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) {
        $out | Where-Object { $_ -match 'error' } | ForEach-Object { Write-Host $_ }
        Write-Host 'Build failed'
        Remove-Item $work -Recurse -Force
        exit 1
    }
}

$runs = @()
foreach ($i in 1..$Repeat) {
    foreach ($p in $projects) {
        # @( ) around the whole `if`: PowerShell would otherwise unwrap a one-item list to a string, and
        # $filters[0] would be its first character.
        $filters = @(if ($Filter) { "FullyQualifiedName~$Filter" }
                     elseif ($maxTestsPerBatch[$p]) { Get-TestBatchFilters "$repo\$p" $maxTestsPerBatch[$p] }
                     else { '' })
        foreach ($b in 0..($filters.Count - 1)) {
            $label = if ($Repeat -gt 1) { "$p [run $i/$Repeat]" } else { $p }
            if ($filters.Count -gt 1) { $label += " [batch $($b + 1)/$($filters.Count)]" }
            $runs += [pscustomobject]@{ Label = $label; Project = $p; Filter = $filters[$b]; Log = "$work\$($runs.Count).log"; Process = $null }
        }
    }
}

function Start-TestRun($run) {
    $dll = "$repo\$($run.Project)\bin\Debug\net10.0\$($run.Project).dll"
    $a = "test `"$dll`" --nologo --logger `"console;verbosity=minimal`""
    if ($run.Filter) { $a += " --filter `"$($run.Filter)`"" }
    $run.Process = Start-Process dotnet -ArgumentList $a -NoNewWindow -PassThru -RedirectStandardOutput $run.Log -RedirectStandardError "$($run.Log).err"
    $null = $run.Process.Handle # without this, ExitCode is not kept
}

$failed = $false
$next = 0
$printed = 0
try {
    while ($printed -lt $runs.Count) {
        while ($next -lt $runs.Count -and @($runs[0..($runs.Count - 1)] | Where-Object { $_.Process -and !$_.Process.HasExited }).Count -lt $Parallel) {
            Start-TestRun $runs[$next]
            $next++
        }

        $run = $runs[$printed]
        if (!$run.Process -or !$run.Process.HasExited) { Start-Sleep -Milliseconds 200; continue }
        $printed++

        $out = @(Get-Content $run.Log) + @(Get-Content "$($run.Log).err")
        $summary = $out | Where-Object { $_ -match '^(Passed|Failed)!' }
        # A crashed testhost still prints "Passed!" for the tests that got to run: don't show that as a pass.
        if ($out -match 'test run was aborted') { $summary = "CRASHED, not all tests ran. $summary" }
        if ($summary) { Write-Host "$($run.Label) : $summary" } else { Write-Host "$($run.Label) : no test summary (no matching tests, or a missing build)" }

        if ($run.Process.ExitCode -ne 0) {
            $failed = $true
            # A crashed testhost still prints "Passed!" for the tests that got to run.
            $out | Where-Object { $_ -match 'test run was aborted|GB of memory' } | ForEach-Object { Write-Host $_ }
            # Failing tests with their message; everything else is dropped.
            for ($n = 0; $n -lt $out.Count; $n++) {
                if ($out[$n] -match '^\s+Failed ' -or $out[$n] -match ': error ') {
                    $out[$n..([Math]::Min($n + 6, $out.Count - 1))] | ForEach-Object { Write-Host $_ }
                }
            }
        }
    }
}
finally {
    # Interrupted (Ctrl+C): don't leave testhosts running.
    $runs | Where-Object { $_.Process -and !$_.Process.HasExited } | ForEach-Object { taskkill /T /F /PID $_.Process.Id | Out-Null }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failed) { exit 1 }
