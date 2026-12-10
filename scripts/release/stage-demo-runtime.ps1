[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $NodeDirectory,
    [string] $StagingRoot,
    [string] $VcRuntimeDirectory
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (!$StagingRoot) { $StagingRoot = Join-Path $repo '.tools/demo-stage' }
$runtime = Join-Path ([IO.Path]::GetFullPath($StagingRoot)) 'runtime'
if (Test-Path -LiteralPath $runtime) { throw 'Use a fresh runtime staging directory.' }
$node = Join-Path $NodeDirectory 'node.exe'
$nodeLicense = Join-Path $NodeDirectory 'LICENSE'
$signature = Get-AuthenticodeSignature -LiteralPath $node
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'OpenJS') {
    throw 'The demo needs the signed official Node.js Windows x64 build.'
}
$versionArch = & $node -p 'process.version + " " + process.arch'
if ($LASTEXITCODE -or $versionArch -notmatch '^v24\.\d+\.\d+ x64$') {
    throw 'Use Node.js 24 LTS Windows x64.'
}

$backend = Join-Path $repo 'backend'
$postgres = Join-Path $repo 'db/first_purchase/node_modules/@embedded-postgres/windows-x64'
$requiredPackages = @{
    'pg' = '8.16.3'
    'sharp' = '0.35.5'
}
foreach ($name in $requiredPackages.Keys) {
    $package = Get-Content -Raw -LiteralPath (Join-Path $backend "node_modules/$name/package.json") | ConvertFrom-Json
    if ($package.version -ne $requiredPackages[$name]) { throw "Install the locked backend dependency $name before staging." }
}
$pgPackage = Get-Content -Raw -LiteralPath (Join-Path $postgres 'package.json') | ConvertFrom-Json
if ($pgPackage.version -ne '16.16.0-beta.19') { throw 'Install the locked embedded PostgreSQL package before staging.' }

$targetBackend = Join-Path $runtime 'backend'
$targetPg = Join-Path $runtime 'db/first_purchase/node_modules/@embedded-postgres'
$targetMigrations = Join-Path $runtime 'db/migrations'
$null = New-Item -ItemType Directory -Path $targetBackend,$targetPg,$targetMigrations,(Join-Path $targetBackend 'node_modules')
Copy-Item -LiteralPath $node -Destination $runtime
Copy-Item -LiteralPath $nodeLicense -Destination (Join-Path $runtime 'NODE-LICENSE.txt')
foreach ($source in @('auth.mjs','catalog-history.mjs','catalog-list.mjs','catalog-media.mjs','catalog-options.mjs',
    'catalog-review-list.mjs','catalog.mjs','demo-routes.mjs','local-demo.mjs','migrate.mjs','role-provision.mjs','server.mjs')) {
    Copy-Item -LiteralPath (Join-Path $backend $source) -Destination $targetBackend
}
Get-ChildItem -LiteralPath (Join-Path $backend 'node_modules') -Directory | Where-Object Name -ne '.bin' |
    Copy-Item -Destination (Join-Path $targetBackend 'node_modules') -Recurse
Copy-Item -LiteralPath $postgres -Destination $targetPg -Recurse

$manifest = Join-Path $repo 'db/migrations/manifest.json'
Copy-Item -LiteralPath $manifest -Destination $targetMigrations
foreach ($entry in (Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json).migrations) {
    Copy-Item -LiteralPath (Join-Path $repo $entry.path) -Destination (Join-Path $runtime $entry.path)
}

if ($VcRuntimeDirectory) {
    $pgBin = Join-Path $targetPg 'windows-x64/native/bin'
    foreach ($name in @('vcruntime140.dll','vcruntime140_1.dll','msvcp140.dll')) {
        $source = Join-Path $VcRuntimeDirectory $name
        $signed = Get-AuthenticodeSignature -LiteralPath $source
        if ($signed.Status -ne 'Valid' -or $signed.SignerCertificate.Subject -notmatch 'Microsoft') {
            throw "Expected an official Microsoft Visual C++ redistributable DLL: $name"
        }
        Copy-Item -LiteralPath $source -Destination $pgBin
        Copy-Item -LiteralPath $source -Destination $runtime
    }
}
Write-Output "Staged offline runtime $versionArch and PostgreSQL $($pgPackage.version) at $runtime"
