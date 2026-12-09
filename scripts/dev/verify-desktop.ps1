$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$localSdk = Join-Path $repoRoot '.tools/dotnet/dotnet.exe'
$dotnetExe = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$expectedSdk = (Get-Content -LiteralPath (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
$privateDirectory = Join-Path ([IO.Path]::GetTempPath()) ('maqtoop-wpf-net10-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($privateDirectory) | Out-Null
$fixtures = @()
$savedEnvironment = @{}
foreach ($name in @('MAQTOOP_ADMIN_RUNTIME', 'MAQTOOP_MERCHANT_RUNTIME', 'MAQTOOP_DESKTOP_SCREENSHOTS')) {
    $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
Push-Location $repoRoot
try {
    $actualSdk = & $dotnetExe --version
    if ($LASTEXITCODE -ne 0 -or $actualSdk.Trim() -ne $expectedSdk) { throw "SDK $expectedSdk is required for final desktop acceptance." }
    & $dotnetExe build apps/desktop/Maqtoop.Desktop.slnx --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'Desktop Release build failed.' }
    node --test scripts/ci/desktop-report.test.mjs
    if ($LASTEXITCODE -ne 0) { throw 'Desktop report guard tests failed.' }
    $env:MAQTOOP_DESKTOP_SCREENSHOTS = Join-Path $privateDirectory 'screens'
    foreach ($role in @('admin', 'merchant')) {
        $runtime = Join-Path $privateDirectory "$role-runtime.json"
        [Environment]::SetEnvironmentVariable("MAQTOOP_$($role.ToUpperInvariant())_RUNTIME", $runtime, 'Process')
        $fixtureScript = Join-Path $repoRoot "scripts/dev/$role-sandbox.mjs"
        $process = Start-Process node -WindowStyle Hidden -ArgumentList @(('"' + $fixtureScript + '"'), '--runtime-file', ('"' + $runtime + '"')) -PassThru -RedirectStandardOutput (Join-Path $privateDirectory "$role.log") -RedirectStandardError (Join-Path $privateDirectory "$role.err")
        $null = $process.Handle
        $fixtures += @{ Process=$process; Runtime=$runtime; Role=$role }
    }
    foreach ($fixture in $fixtures) {
        for ($attempt=0; $attempt -lt 120 -and !(Test-Path -LiteralPath $fixture.Runtime); $attempt++) {
            if ($fixtures.Where({ $_.Process.HasExited }).Count) { throw 'A synthetic fixture exited before readiness; diagnostics remain in the private directory.' }
            Start-Sleep -Seconds 1
        }
        if (!(Test-Path -LiteralPath $fixture.Runtime)) { throw 'Synthetic fixture readiness timed out.' }
    }
    # The explicit host selects the verified private .NET10 installation even
    # when the machine-wide runtime is older. No target framework override.
    $reportPath = Join-Path $privateDirectory 'desktop-net10-report.json'
    & $dotnetExe apps/desktop/Maqtoop.Desktop.Tests/bin/Release/net10.0-windows/Maqtoop.Desktop.Tests.dll | Set-Content -LiteralPath $reportPath -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Desktop acceptance runner failed; private sanitized report retained.' }
    node scripts/ci/desktop-report.mjs $reportPath
    if ($LASTEXITCODE -ne 0) { throw 'Desktop acceptance evidence rejected.' }
} finally {
    $cleanupFailures = @()
    foreach ($fixture in $fixtures) {
        try {
            if (Test-Path -LiteralPath $fixture.Runtime) {
                $info = Get-Content -LiteralPath $fixture.Runtime -Raw | ConvertFrom-Json
                $fixturePath = [IO.Path]::GetFullPath($info.privateDirectory)
                $expectedPrefix = Join-Path ([IO.Path]::GetTempPath()) "maqtoop-$($fixture.Role)-sandbox-"
                if (!$fixturePath.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected synthetic fixture path.' }
                $controlUri = [Uri]$info.controlUrl
                if (!$controlUri.IsLoopback -or $controlUri.Scheme -ne 'http') { throw 'Unexpected synthetic controller address.' }
                $headers = @{ Authorization='Bearer ' + $info.controlToken }
                Invoke-RestMethod -Uri ([Uri]::new($controlUri, '/shutdown')) -Method Post -Headers $headers -TimeoutSec 10 | Out-Null
                if (!$fixture.Process.WaitForExit(20000) -or $fixture.Process.ExitCode -ne 0) { throw 'Synthetic fixture did not exit cleanly.' }
                if (Test-Path -LiteralPath (Join-Path $fixturePath 'data/postmaster.pid')) { throw 'PostgreSQL did not finish graceful shutdown.' }
                Write-Output "$($fixture.Role) fixture and PostgreSQL stopped cleanly."
            }
        } catch { $cleanupFailures += "$($fixture.Role) fixture cleanup failed; private diagnostics retained." }
        finally {
            if (!$fixture.Process.HasExited) { Stop-Process -Id $fixture.Process.Id -ErrorAction Continue }
        }
    }
    foreach ($name in $savedEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process') }
    Pop-Location
    if ($cleanupFailures.Count) { throw ($cleanupFailures -join ' ') }
}
Write-Output "VERIFIED SDK $actualSdk; private report: $reportPath"
