[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $NodeDirectory,
    [string] $StagingRoot,
    [string] $VcRuntimeDirectory,
    [ValidateSet('x64', 'x86')][string] $Architecture = 'x64',
    [string] $PostgresDirectory,
    [string] $NodeModulesDirectory
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (!$StagingRoot) { $StagingRoot = Join-Path $repo '.tools/demo-stage' }
$runtime = Join-Path ([IO.Path]::GetFullPath($StagingRoot)) 'runtime'
if (Test-Path -LiteralPath $runtime) { throw 'Use a fresh runtime staging directory.' }
$node = Join-Path $NodeDirectory 'node.exe'
$nodeLicense = Join-Path $NodeDirectory 'LICENSE'
if (!(Test-Path -LiteralPath $nodeLicense -PathType Leaf)) {
    throw "NodeDirectory must contain the LICENSE file from the official Node.js Windows distribution."
}
$signature = Get-AuthenticodeSignature -LiteralPath $node
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'OpenJS') {
    throw 'The demo needs a signed official Node.js Windows build.'
}
$versionArch = & $node -p "process.version + ' ' + process.arch"
$backend = Join-Path $repo 'backend'
if ($Architecture -eq 'x86') {
    if ($LASTEXITCODE -or $versionArch -notmatch '^v22\.\d+\.\d+ ia32$') { throw 'Use Node.js 22 LTS Windows x86.' }
    if (!$PostgresDirectory -or !$NodeModulesDirectory) {
        throw 'For x86, pass the PostgreSQL installation tree and the x86 backend node_modules directory.'
    }
} else {
    if ($LASTEXITCODE -or $versionArch -notmatch '^v24\.\d+\.\d+ x64$') { throw 'Use Node.js 24 LTS Windows x64.' }
    if (!$NodeModulesDirectory) { $NodeModulesDirectory = Join-Path $backend 'node_modules' }
}
$requiredPackages = @{
    'pg' = '8.16.3'
    'sharp' = '0.35.5'
}
foreach ($name in $requiredPackages.Keys) {
    $package = Get-Content -Raw -LiteralPath (Join-Path $NodeModulesDirectory "$name/package.json") | ConvertFrom-Json
    if ($package.version -ne $requiredPackages[$name]) { throw "Install the locked backend dependency $name before staging." }
}
$postgresPackage = Join-Path $repo 'db/first_purchase/node_modules/@embedded-postgres/windows-x64'
if ($Architecture -eq 'x64') {
    $pgPackage = Get-Content -Raw -LiteralPath (Join-Path $postgresPackage 'package.json') | ConvertFrom-Json
    if ($pgPackage.version -ne '16.16.0-beta.19') { throw 'Install the locked embedded PostgreSQL package before staging.' }
}

$targetBackend = Join-Path $runtime 'backend'
$targetPg = Join-Path $runtime 'db/first_purchase/node_modules/@embedded-postgres'
$targetMigrations = Join-Path $runtime 'db/migrations'
$null = New-Item -ItemType Directory -Path $targetBackend,$targetMigrations,(Join-Path $targetBackend 'node_modules')
Copy-Item -LiteralPath $node -Destination $runtime
Copy-Item -LiteralPath $nodeLicense -Destination (Join-Path $runtime 'NODE-LICENSE.txt')
foreach ($source in @('auth.mjs','backup.mjs','catalog-history.mjs','catalog-list.mjs','catalog-media.mjs','catalog-options.mjs',
    'catalog-review-list.mjs','catalog.mjs','demo-routes.mjs','local-demo.mjs','migrate.mjs','ops-routes.mjs','role-provision.mjs','server.mjs')) {
    Copy-Item -LiteralPath (Join-Path $backend $source) -Destination $targetBackend
}
Get-ChildItem -LiteralPath $NodeModulesDirectory -Directory | Where-Object Name -ne '.bin' |
    Copy-Item -Destination (Join-Path $targetBackend 'node_modules') -Recurse
if ($Architecture -eq 'x86') {
    $targetX86 = Join-Path $runtime 'postgres'
    $null = New-Item -ItemType Directory -Path $targetX86
    foreach ($part in @('bin', 'lib', 'share')) {
        Copy-Item -LiteralPath (Join-Path $PostgresDirectory $part) -Destination $targetX86 -Recurse
    }
    $postgresLicense = Join-Path $PostgresDirectory 'COPYRIGHT'
    if (!(Test-Path -LiteralPath $postgresLicense -PathType Leaf)) {
        $postgresLicense = Join-Path $PostgresDirectory 'LICENSE-postgresql.txt'
    }
    Copy-Item -LiteralPath $postgresLicense -Destination (Join-Path $targetX86 'COPYRIGHT')
    $pgBin = Join-Path $targetX86 'bin'
} else {
    $null = New-Item -ItemType Directory -Path $targetPg
    Copy-Item -LiteralPath $postgresPackage -Destination $targetPg -Recurse
    $pgBin = Join-Path $targetPg 'windows-x64/native/bin'
}

$manifest = Join-Path $repo 'db/migrations/manifest.json'
Copy-Item -LiteralPath $manifest -Destination $targetMigrations
foreach ($entry in (Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json).migrations) {
    Copy-Item -LiteralPath (Join-Path $repo $entry.path) -Destination (Join-Path $runtime $entry.path)
}

if ($VcRuntimeDirectory) {
    $dlls = @('vcruntime140.dll', 'msvcp140.dll')
    if ($Architecture -eq 'x64') { $dlls += 'vcruntime140_1.dll' }
    foreach ($name in $dlls) {
        $source = Join-Path $VcRuntimeDirectory $name
        $signed = Get-AuthenticodeSignature -LiteralPath $source
        if ($signed.Status -ne 'Valid' -or $signed.SignerCertificate.Subject -notmatch 'Microsoft') {
            throw "Expected an official Microsoft Visual C++ redistributable DLL: $name"
        }
        Copy-Item -LiteralPath $source -Destination $pgBin
        Copy-Item -LiteralPath $source -Destination $runtime
    }
}
$pgVersion = & (Join-Path $pgBin 'postgres.exe') --version
if ($LASTEXITCODE -or $pgVersion -notmatch '^postgres \(PostgreSQL\) 16\.16(?:\s|$)') { throw 'Expected PostgreSQL 16.16.' }
Write-Output "Staged offline runtime $versionArch and $pgVersion at $runtime"
