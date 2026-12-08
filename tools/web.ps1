<#
.SYNOPSIS
  Build and serve the web core (HandsLiftedApp.WebCore, the phase 3 portal slice).

.EXAMPLES
  tools\web.ps1 publish          # incremental publish to HandsLiftedApp.WebCore\bin\Release\net10.0\publish\wwwroot
  tools\web.ps1 publish -Clean   # delete obj/bin first (do this after changing project settings or when a run behaves oddly:
                                 # stale outputs in obj\...\webcil\publish keep being published)
  tools\web.ps1 serve [-Port 8124]   # dev server on http://127.0.0.1:8124 (also maps /fonts/ to C:\Windows\Fonts, proxies /api/ to PocketBase on :8090)
  tools\web.ps1 test             # node tests of the page's logic
#>
param(
    [Parameter(Mandatory)][ValidateSet('publish', 'serve', 'test')][string]$Command,
    [switch]$Clean,
    [int]$Port = 8124
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
$web = Join-Path $repo 'HandsLiftedApp.WebCore'

switch ($Command) {
    'publish' {
        if ($Clean) { Remove-Item -Recurse -Force (Join-Path $web 'obj'), (Join-Path $web 'bin') -ErrorAction SilentlyContinue }
        dotnet publish $web -c Release -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
    }
    'serve' {
        node (Join-Path $web 'serve.mjs') $Port
    }
    'test' {
        node --test (Join-Path $web 'test\song-mapping.test.mjs') (Join-Path $web 'test\plan-model.test.mjs') (Join-Path $web 'test\merge-flow.test.mjs') (Join-Path $web 'test\md5.test.mjs') (Join-Path $web 'test\media-model.test.mjs') (Join-Path $web 'test\uuid.test.mjs') (Join-Path $web 'test\gate.test.mjs')   # page-side logic (no browser needed)
    }
}
