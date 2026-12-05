<#
.SYNOPSIS
  Local dev PocketBase for the portal (HandsLiftedApp.Server). Dev only: throwaway data in HandsLiftedApp.Server\bin\data.

.EXAMPLES
  tools\server.ps1 install     # download the pinned PocketBase release into HandsLiftedApp.Server\bin\pocketbase (asks nothing: run it deliberately)
  tools\server.ps1 start       # serve on http://127.0.0.1:8090 with the repo's pb_migrations / pb_hooks (blocks; Ctrl+C stops)
  tools\server.ps1 seed        # (server running) create the dev superuser and a dev app user
  tools\server.ps1 test        # node --test against a fresh throw-away PocketBase on a random port
#>
param(
    [Parameter(Mandatory)][ValidateSet('install', 'start', 'seed', 'test')][string]$Command,
    [int]$Port = 8090
)

$ErrorActionPreference = 'Stop'
$Version = '0.40.6'
$repo = Split-Path $PSScriptRoot -Parent
$server = Join-Path $repo 'HandsLiftedApp.Server'
$bin = Join-Path $server 'bin\pocketbase'
$exe = Join-Path $bin 'pocketbase.exe'
$data = Join-Path $server 'bin\data'

# Dev-only credentials (local throw-away data, never a real account).
$devSuperuser = 'admin@example.test'
$devUser = 'dev@example.test'
$devPassword = 'dev-password-1234'

switch ($Command) {
    'install' {
        New-Item -ItemType Directory -Force $bin | Out-Null
        $zip = Join-Path $bin "pocketbase_$Version.zip"
        Invoke-WebRequest "https://github.com/pocketbase/pocketbase/releases/download/v$Version/pocketbase_${Version}_windows_amd64.zip" -OutFile $zip
        Expand-Archive $zip -DestinationPath $bin -Force
        Remove-Item $zip
        & $exe --version
    }
    'start' {
        & $exe serve --dir=$data --hooksDir=(Join-Path $server 'pb_hooks') --migrationsDir=(Join-Path $server 'pb_migrations') --http="127.0.0.1:$Port"
    }
    'seed' {
        & $exe superuser upsert $devSuperuser $devPassword --dir=$data
        $base = "http://127.0.0.1:$Port"
        $auth = Invoke-RestMethod "$base/api/collections/_superusers/auth-with-password" -Method Post -ContentType 'application/json' `
            -Body (@{ identity = $devSuperuser; password = $devPassword } | ConvertTo-Json)
        $headers = @{ Authorization = $auth.token }
        $existing = Invoke-RestMethod "$base/api/collections/users/records?filter=email='$devUser'" -Headers $headers
        if ($existing.totalItems -eq 0) {
            Invoke-RestMethod "$base/api/collections/users/records" -Method Post -Headers $headers -ContentType 'application/json' `
                -Body (@{ email = $devUser; password = $devPassword; passwordConfirm = $devPassword; role = 'admin'; name = 'Dev user'; emailVisibility = $true; verified = $true } | ConvertTo-Json) | Out-Null
            "created $devUser"
        } else { "$devUser already exists" }
        "login on the page with $devUser / $devPassword"
    }
    'test' {
        $env:POCKETBASE_EXE = $exe
        node --test (Join-Path $server 'test\api.test.mjs')
    }
}
