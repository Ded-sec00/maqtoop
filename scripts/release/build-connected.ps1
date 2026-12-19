[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $StagingRoot,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $InnoCompiler = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string] $Version='0.3.0'
)
$ErrorActionPreference='Stop'
if (!(Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) { throw 'Inno Setup compiler missing' }
$work=Join-Path $StagingRoot ('connected-'+[Guid]::NewGuid().ToString('N'))
& "$PSScriptRoot/build-demo-installers.ps1" -PublishOnly -StagingRoot $work -Version $Version
$pub=@(Get-ChildItem -LiteralPath $work -Directory -Filter 'publish-*')
if ($pub.Count -ne 1) { throw 'Expected one clean Windows publish directory' }
$payload=$pub[0].FullName
$dest=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
foreach ($role in 'Admin','Merchant') {
    $app=Join-Path $payload $role.ToLowerInvariant()
    if (Get-ChildItem $app -File -Recurse | Where-Object Name -in 'api-url.txt','connected-url.txt','node.exe','postgres.exe','local-runtime.json') {
        throw 'Unexpected local server files or address in payload'
    }
    $setup="Maqtoop-$role-Connected-x64"
    & $InnoCompiler '/Q' "/O$dest" "/F$setup" "/DRole=$role" "/DAppVersion=$Version" "/DAppPayload=$app" "/DDesktopRuntime=$payload\dotnet" "$PSScriptRoot/maqtoop-connected.iss"
    if ($LASTEXITCODE -ne 0) { throw "Compiler failed for $role" }
    Get-Item -LiteralPath (Join-Path $dest "$setup.exe")
}