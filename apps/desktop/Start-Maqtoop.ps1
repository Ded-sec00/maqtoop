param(
    [ValidateSet('admin', 'merchant')][string]$Role = 'admin',
    [string]$DotnetPath = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$projectName = if ($Role -eq 'admin') { 'Maqtoop.Admin' } else { 'Maqtoop.Merchant' }
$projectPath = Join-Path $PSScriptRoot "$Role\$projectName.csproj"
& $DotnetPath run --project $projectPath --configuration Release
if ($LASTEXITCODE -ne 0) { throw "تعذر تشغيل التطبيق. يلزم .NET 10 SDK؛ استخدم -DotnetPath لتحديد مساره." }
