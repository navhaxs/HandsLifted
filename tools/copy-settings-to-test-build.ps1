<#
.SYNOPSIS
  Copy the installed/main copy's settings into the test profile used by tools\run-test-build.ps1.

  Overwrites the test profile's settings. Sign-ins (Google token, browser data) and caches are not copied.
  The settings point at the same library, media and theme folders as the main copy, so editing a song,
  slide block or theme in the test build changes the real file.

.EXAMPLES
  tools\copy-settings-to-test-build.ps1
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$source = Join-Path $env:APPDATA 'HandsLifted'
$target = Join-Path $env:TEMP 'handslifted-test-build\profile'

if (-not (Test-Path (Join-Path $source 'appstate.json'))) { throw "no settings found in $source" }

# a running test build would write its own settings back over the copy when it closes
$running = Get-Process HandsLiftedApp.Desktop -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith("$repo\", [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw "close the test build first (pid $($running.Id -join ', '))" }

New-Item -ItemType Directory -Force $target | Out-Null

foreach ($name in 'appstate.json', 'library.yml', 'HandsLiftedApp.UserConfig.json', 'logging.yml', 'SlideThemes') {
    $from = Join-Path $source $name
    if (-not (Test-Path $from)) { continue }
    $to = Join-Path $target $name
    if (Test-Path $to) { Remove-Item $to -Recurse -Force }
    Copy-Item $from $to -Recurse
    Write-Host "copied $name"
}

Write-Host "settings copied to $target"
Write-Warning 'The test build now uses your real library, media and theme folders: edits there are real.'
