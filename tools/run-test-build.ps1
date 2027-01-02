<#
.SYNOPSIS
  Build this checkout in Debug and launch it for hand testing, with NDI and remote control off.

.EXAMPLES
  tools\run-test-build.ps1              # throw-away profile (kept between runs in %TEMP%)
  tools\run-test-build.ps1 -RealData    # your real %APPDATA%\HandsLifted (edits are real)
  tools\run-test-build.ps1 -NoBuild
#>
param(
    [switch]$RealData,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"

if (-not $NoBuild) {
    dotnet build "$repo\HandsLiftedApp.Desktop\HandsLiftedApp.Desktop.csproj" -nologo -v q -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}

# no Windows Firewall prompts for a throw-away build
$env:HANDSLIFTED_NO_NDI = '1'
$env:HANDSLIFTED_NO_REMOTE_CONTROL = '1'
Remove-Item Env:HANDSLIFTED_DEVTOOLS_PORT -ErrorAction SilentlyContinue

if ($RealData) {
    Remove-Item Env:HANDSLIFTED_DATA_DIR -ErrorAction SilentlyContinue
    $profileName = 'REAL'
} else {
    $env:HANDSLIFTED_DATA_DIR = Join-Path $env:TEMP 'handslifted-test-build\profile'
    New-Item -ItemType Directory -Force $env:HANDSLIFTED_DATA_DIR | Out-Null
    $profileName = $env:HANDSLIFTED_DATA_DIR
}

$exe = "$repo\HandsLiftedApp.Desktop\bin\Debug\net10.0\HandsLiftedApp.Desktop.exe"
$process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
Write-Host "launched pid $($process.Id) from $repo (profile: $profileName)"
