[CmdletBinding()]
param(
    [string] $StagingRoot,
    [string] $OutputDirectory,
    [string] $DotnetRoot,
    [string] $InnoCompiler,
    [ValidateSet('x64', 'x86')][string] $Architecture = 'x64',
    [ValidateSet(14393, 17763)][int] $MinimumWindowsBuild = 17763,
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')]
    [string] $Version = '0.1.0',
    [switch] $LocalSuite,
    [switch] $PublishOnly
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$StagingRoot) { $StagingRoot = Join-Path $repoRoot '.tools/demo-stage' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repoRoot '.tools/demo-delivery' }
if (!$DotnetRoot) { $DotnetRoot = Join-Path $repoRoot $(if ($Architecture -eq 'x86') { '.tools/dotnet-x86' } else { '.tools/dotnet' }) }
if (!$InnoCompiler) { $InnoCompiler = Join-Path $repoRoot '.tools/inno-setup/ISCC.exe' }
$StagingRoot = [IO.Path]::GetFullPath($StagingRoot)

function Get-PeMachine([string] $Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw "Invalid executable: $Path" }
        $reader.BaseStream.Position = 0x3C
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550) { throw "Invalid PE signature: $Path" }
        return $reader.ReadUInt16()
    } finally { $reader.Dispose() }
}

$expectedMachine = if ($Architecture -eq 'x86') { 0x14C } else { 0x8664 }
$dotnet = Join-Path $DotnetRoot 'dotnet.exe'
$fxrRoot = Join-Path $DotnetRoot 'host/fxr'
$coreRoot = Join-Path $DotnetRoot 'shared/Microsoft.NETCore.App'
$desktopRoot = Join-Path $DotnetRoot 'shared/Microsoft.WindowsDesktop.App'
if (!(Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    throw "The Windows $Architecture .NET 10 SDK is missing. Pass its install folder with -DotnetRoot."
}
if ((Get-PeMachine $dotnet) -ne $expectedMachine -or
    !(Test-Path -LiteralPath (Join-Path $DotnetRoot "packs/Microsoft.NETCore.App.Host.win-$Architecture") -PathType Container)) {
    throw "Use the $Architecture Windows build of the .NET 10 SDK."
}

$runtimeVersion = Get-ChildItem -LiteralPath $desktopRoot -Directory |
    Where-Object {
        $_.Name -match '^10\.\d+\.\d+$' -and
        (Test-Path -LiteralPath (Join-Path $coreRoot "$($_.Name)/coreclr.dll") -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $fxrRoot "$($_.Name)/hostfxr.dll") -PathType Leaf)
    } |
    Sort-Object { [version] $_.Name } -Descending |
    Select-Object -First 1 -ExpandProperty Name
if (!$runtimeVersion) {
    throw 'The SDK must include matching stable .NET 10 core, Windows Desktop and host libraries.'
}

$demoRuntime = Join-Path $StagingRoot 'runtime'
if (!$PublishOnly) {
    if (!(Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) {
        throw 'Inno Setup 6.5 or later is required. Pass the path to its ISCC.exe using -InnoCompiler.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $demoRuntime 'node.exe') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $demoRuntime 'backend/local-demo.mjs') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $demoRuntime 'db') -PathType Container)) {
        throw 'Prepare runtime/node.exe, runtime/backend/local-demo.mjs and runtime/db/ in the staging directory.'
    }
    $pgRoot = if ($Architecture -eq 'x86') { 'postgres' } else { 'db/first_purchase/node_modules/@embedded-postgres/windows-x64/native' }
    foreach ($file in @('node.exe', "$pgRoot/bin/postgres.exe", "$pgRoot/bin/initdb.exe", "$pgRoot/bin/pg_ctl.exe")) {
        if ((Get-PeMachine (Join-Path $demoRuntime $file)) -ne $expectedMachine) { throw "Architecture mismatch in $file for $Architecture." }
    }
    $unexpected = Get-ChildItem -LiteralPath $demoRuntime -Force -Recurse -File |
        Where-Object { $_.Name -match '^\.env($|\.)|\.(dump|pfx|p12|key|log)$|^PG_VERSION$' } |
        Select-Object -First 1
    if ($unexpected) { throw "The demo runtime staging contains an unexpected file: $($unexpected.FullName)" }
}

$buildRoot = Join-Path $StagingRoot ('publish-' + [guid]::NewGuid().ToString('N'))
$desktopRuntime = Join-Path $buildRoot 'dotnet'
[IO.Directory]::CreateDirectory($buildRoot) | Out-Null
$nugetConfig = Join-Path $buildRoot 'NuGet.Config'
# The desktop applications have no NuGet dependencies beyond the installed SDK packs.
[IO.File]::WriteAllText($nugetConfig, '<configuration><packageSources><clear /></packageSources></configuration>')
[IO.Directory]::CreateDirectory((Join-Path $desktopRuntime 'host/fxr')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $desktopRuntime 'shared/Microsoft.NETCore.App')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $desktopRuntime 'shared/Microsoft.WindowsDesktop.App')) | Out-Null
Copy-Item -LiteralPath (Join-Path $fxrRoot $runtimeVersion) -Destination (Join-Path $desktopRuntime 'host/fxr') -Recurse
Copy-Item -LiteralPath (Join-Path $coreRoot $runtimeVersion) -Destination (Join-Path $desktopRuntime 'shared/Microsoft.NETCore.App') -Recurse
Copy-Item -LiteralPath (Join-Path $desktopRoot $runtimeVersion) -Destination (Join-Path $desktopRuntime 'shared/Microsoft.WindowsDesktop.App') -Recurse
Copy-Item -LiteralPath (Join-Path $DotnetRoot 'LICENSE.txt'), (Join-Path $DotnetRoot 'ThirdPartyNotices.txt') -Destination $desktopRuntime

$rolesToPublish = if ($LocalSuite) { @('Admin', 'Merchant', 'LocalHost') } else { @('Admin', 'Merchant') }
foreach ($role in $rolesToPublish) {
    $assembly = "Maqtoop.$role"
    $project = Join-Path $repoRoot "apps/desktop/$assembly/$assembly.csproj"
    $appPayload = Join-Path $buildRoot $(if ($role -eq 'LocalHost') { 'host' } else { $role.ToLowerInvariant() })
    $buildProperties = @('-p:UseArtifactsOutput=true', "-p:ArtifactsPath=$(Join-Path $buildRoot 'artifacts')")
    & $dotnet restore $project --configfile $nugetConfig @buildProperties
    if ($LASTEXITCODE -ne 0) { throw "Restoring $assembly failed with exit code $LASTEXITCODE." }
    $publishArgs = @(
        'publish', $project, '-c', 'Release', '--self-contained', 'false', '--no-restore', '-o', $appPayload,
        '-p:AppHostDotNetSearch=AppRelative', '-p:AppHostRelativeDotNet=dotnet',
        '-p:DebugType=None', '-p:DebugSymbols=false'
    )
    & $dotnet @publishArgs @buildProperties
    if ($LASTEXITCODE -ne 0) { throw "Publishing $assembly failed with exit code $LASTEXITCODE." }
    if ((Get-PeMachine (Join-Path $appPayload "$assembly.exe")) -ne $expectedMachine) {
        throw "The published entry point for $assembly is not $Architecture."
    }
}

Write-Output "Published $Architecture applications ($($rolesToPublish -join ', ')) with private .NET $runtimeVersion in $buildRoot"
if ($PublishOnly) { return }

$setupOutput = [IO.Directory]::CreateDirectory((Join-Path $buildRoot 'setup')).FullName
if ($LocalSuite) {
    if ($Architecture -ne 'x64') { throw 'Local suite requires x64.' }
    $installer = Join-Path $PSScriptRoot 'maqtoop-local-suite.iss'
    $name = 'Maqtoop-Local-Suite-x64'
    & $InnoCompiler '/Q' "/O$setupOutput" "/F$name" "/DAppVersion=$Version" "/DPayload=$buildRoot" "/DRuntime=$demoRuntime" $installer
    if ($LASTEXITCODE -ne 0) { throw 'Building local suite failed' }
    $folder = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
    Copy-Item -LiteralPath "$setupOutput/$name.exe" -Destination $folder -Force
    Get-Item -LiteralPath "$folder/$name.exe"
    return
}
$installer = Join-Path $PSScriptRoot 'maqtoop-demo.iss'
$setups = foreach ($role in 'Admin', 'Merchant') { "$role-Setup-$Architecture.exe" }
foreach ($role in 'Admin', 'Merchant') {
    $appPayload = Join-Path $buildRoot ($role.ToLowerInvariant())
    $setupName = "$role-Setup-$Architecture"
    $compileArgs = @(
        '/Qp', "/O$setupOutput", "/F$setupName", "/DRole=$role", "/DAppVersion=$Version",
        "/DAppArchitecture=$Architecture", "/DMinimumWindowsBuild=$MinimumWindowsBuild",
        "/DAppPayload=$appPayload", "/DDesktopRuntime=$desktopRuntime", "/DDemoRuntime=$demoRuntime", $installer
    )
    & $InnoCompiler @compileArgs
    if ($LASTEXITCODE -ne 0) { throw "Building $setupName.exe failed with exit code $LASTEXITCODE." }
    if (!(Test-Path -LiteralPath (Join-Path $setupOutput "$setupName.exe") -PathType Leaf)) {
        throw "The compiled $setupName.exe installer is missing."
    }
}

$outputDirectory = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
foreach ($setup in $setups) {
    Copy-Item -LiteralPath (Join-Path $setupOutput $setup) -Destination $outputDirectory -Force
    Get-Item -LiteralPath (Join-Path $outputDirectory $setup)
}
