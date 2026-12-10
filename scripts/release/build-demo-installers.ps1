[CmdletBinding()]
param(
    [string] $StagingRoot,
    [string] $OutputDirectory,
    [string] $DotnetRoot,
    [string] $InnoCompiler,
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')]
    [string] $Version = '0.1.0',
    [switch] $PublishOnly
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$StagingRoot) { $StagingRoot = Join-Path $repoRoot '.tools/demo-stage' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repoRoot '.tools/demo-delivery' }
if (!$DotnetRoot) { $DotnetRoot = Join-Path $repoRoot '.tools/dotnet' }
if (!$InnoCompiler) { $InnoCompiler = Join-Path $repoRoot '.tools/inno-setup/ISCC.exe' }
$StagingRoot = [IO.Path]::GetFullPath($StagingRoot)

$dotnet = Join-Path $DotnetRoot 'dotnet.exe'
$fxrRoot = Join-Path $DotnetRoot 'host/fxr'
$coreRoot = Join-Path $DotnetRoot 'shared/Microsoft.NETCore.App'
$desktopRoot = Join-Path $DotnetRoot 'shared/Microsoft.WindowsDesktop.App'
if (!(Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    throw 'The Windows x64 .NET 10 SDK is missing. Run scripts/dev/install-desktop-sdk.ps1 or pass -DotnetRoot.'
}
if (!(Test-Path -LiteralPath (Join-Path $DotnetRoot 'packs/Microsoft.NETCore.App.Host.win-x64') -PathType Container)) {
    throw 'Use the x64 Windows build of the .NET 10 SDK.'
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

foreach ($role in 'Admin', 'Merchant') {
    $assembly = "Maqtoop.$role"
    $project = Join-Path $repoRoot "apps/desktop/$assembly/$assembly.csproj"
    $appPayload = Join-Path $buildRoot ($role.ToLowerInvariant())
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
    if (!(Test-Path -LiteralPath (Join-Path $appPayload "$assembly.exe") -PathType Leaf)) {
        throw "The published entry point is missing for $assembly."
    }
}

Write-Output "Published both applications with private .NET $runtimeVersion in $buildRoot"
if ($PublishOnly) { return }

$setupOutput = [IO.Directory]::CreateDirectory((Join-Path $buildRoot 'setup')).FullName
$installer = Join-Path $PSScriptRoot 'maqtoop-demo.iss'
$setups = foreach ($role in 'Admin', 'Merchant') { "$role-Setup-x64.exe" }
foreach ($role in 'Admin', 'Merchant') {
    $appPayload = Join-Path $buildRoot ($role.ToLowerInvariant())
    $setupName = "$role-Setup-x64"
    $compileArgs = @(
        '/Qp', "/O$setupOutput", "/F$setupName", "/DRole=$role", "/DAppVersion=$Version",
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
