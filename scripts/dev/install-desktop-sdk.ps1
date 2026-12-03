$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdkVersion = '10.0.404'
# Microsoft release metadata, stable release dated 2026-11-10.
$expectedHash = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
$uri = "https://dotnetcli.azureedge.net/dotnet/Sdk/$sdkVersion/dotnet-sdk-$sdkVersion-win-x64.zip"
$target = Join-Path $repoRoot '.tools/dotnet'
$downloadDir = Join-Path $repoRoot '.tools/sdk-download'
[IO.Directory]::CreateDirectory($downloadDir) | Out-Null
$client = [Net.Http.HttpClient]::new()
$client.Timeout = [TimeSpan]::FromHours(2)
try {
    $head = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Head, $uri)
    $response = $client.SendAsync($head).GetAwaiter().GetResult()
    $response.EnsureSuccessStatusCode() | Out-Null
    $size = $response.Content.Headers.ContentLength
    $response.Dispose(); $head.Dispose()
    if (!$size -or $size -gt 500000000) { throw 'Unexpected SDK archive size.' }
    $archive = Join-Path $downloadDir 'sdk.zip'
    $downloaded = if (Test-Path -LiteralPath $archive) { (Get-Item -LiteralPath $archive).Length } else { 0L }
    if ($downloaded -gt $size) { throw 'Unexpected existing archive size.' }
    if ($downloaded -lt $size) {
        $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get, $uri)
        if ($downloaded -gt 0) { $request.Headers.Range = [Net.Http.Headers.RangeHeaderValue]::new($downloaded, $null) }
        $result = $client.SendAsync($request, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        $result.EnsureSuccessStatusCode() | Out-Null
        if ($downloaded -gt 0 -and [int]$result.StatusCode -ne 206) { $result.Dispose(); $request.Dispose(); throw 'Server did not honor resume range.' }
        $output = [IO.File]::Open($archive, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        $input = $result.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        try {
            $buffer = [byte[]]::new(65536); $nextProgress = $downloaded + 8388608
            while (($read = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $output.Write($buffer, 0, $read); $downloaded += $read
                if ($downloaded -gt $size) { throw 'Unexpected archive response size.' }
                if ($downloaded -ge $nextProgress) { Write-Output "SDK download: $downloaded / $size bytes"; $nextProgress = $downloaded + 8388608 }
            }
        } finally { $input.Dispose(); $output.Dispose(); $result.Dispose(); $request.Dispose() }
        if ($downloaded -ne $size) { throw 'SDK download interrupted; rerun to resume.' }
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ne $expectedHash) { throw 'SDK SHA512 verification failed.' }
    [IO.Directory]::CreateDirectory($target) | Out-Null
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $target, $true)
    & (Join-Path $target 'dotnet.exe') --list-sdks
    if ($LASTEXITCODE -ne 0) { throw 'SDK verification failed.' }
} finally { $client.Dispose() }
