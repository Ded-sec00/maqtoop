param(
    [Parameter(Mandatory)][ValidateSet('admin','merchant')][string]$App,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $output) { throw 'Choose a fresh evidence directory.' }
$localSdk = Join-Path $repoRoot '.tools/dotnet/dotnet.exe'
$dotnetExe = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$project = if ($App -eq 'admin') { 'Maqtoop.Admin' } else { 'Maqtoop.Merchant' }
$expectedScreens = if ($App -eq 'admin') { 44 } else { 15 }

Push-Location $repoRoot
try {
    $projectDirectory = "apps/desktop/$project"
    & $dotnetExe build "$projectDirectory/$project.csproj" --configuration Release
    if ($LASTEXITCODE -ne 0) { throw "Release build failed for $project." }
    $assembly = "$projectDirectory/bin/Release/net10.0-windows/$project.dll"
    foreach ($mode in @('--exercise', '--capture')) {
        & $dotnetExe $assembly $mode $output
        if ($LASTEXITCODE -ne 0) { throw "$project $mode exited with code $LASTEXITCODE." }
    }
    $interactions = Get-Content -Encoding utf8 -Raw -LiteralPath (Join-Path $output 'interactions.json') | ConvertFrom-Json
    $screens = Get-Content -Encoding utf8 -Raw -LiteralPath (Join-Path $output 'verification.json') | ConvertFrom-Json
    if ($interactions.role -ne $App -or $interactions.success -ne $true -or $interactions.checks -lt 1 -or
        $screens.role -ne $App -or $screens.renderer -ne 'WPF' -or $screens.screens -ne $expectedScreens) {
        throw "Incomplete WPF interface evidence for $project."
    }
    Write-Output "$project verified $($interactions.checks) interactions and $($screens.screens) screens."
} finally { Pop-Location }
