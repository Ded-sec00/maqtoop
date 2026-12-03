param(
    [ValidateSet('admin','merchant')][string]$App = 'merchant',
    [string]$ApiUrl = 'http://127.0.0.1:3000'
)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$localSdk = Join-Path $repoRoot '.tools/dotnet/dotnet.exe'
$dotnetExe = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$projectName = if ($App -eq 'admin') { 'Maqtoop.Admin' } else { 'Maqtoop.Merchant' }
$savedApiUrl = $env:MAQTOOP_API_URL
$savedDotnetRoot = $env:DOTNET_ROOT_X64
if (Test-Path -LiteralPath $localSdk) { $env:DOTNET_ROOT_X64 = Split-Path -Parent $localSdk }
# URL validation and identity validation also occur inside the native app.
$env:MAQTOOP_API_URL = $ApiUrl
Push-Location $repoRoot
try {
    & $dotnetExe run --project "apps/desktop/$projectName/$projectName.csproj"
    if ($LASTEXITCODE -ne 0) { throw "Desktop exited with code $LASTEXITCODE. Install the SDK pinned in global.json and retry." }
} finally { $env:MAQTOOP_API_URL = $savedApiUrl; $env:DOTNET_ROOT_X64 = $savedDotnetRoot; Pop-Location }
