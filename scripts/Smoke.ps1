$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$logDirectory = Join-Path $repoRoot '.local'
New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null

function Get-FreePort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

function Wait-Healthy([string]$Url, [System.Diagnostics.Process]$Process) {
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        if ($Process.HasExited) { throw "Application exited. Check $logDirectory" }
        try {
            $null = Invoke-WebRequest "$Url/health" -UseBasicParsing -TimeoutSec 1
            return
        } catch { Start-Sleep -Milliseconds 250 }
    }
    throw "Startup timed out: $Url"
}

function Assert-True([bool]$Value, [string]$Message) {
    if (!$Value) { throw $Message }
    Write-Host "PASS: $Message"
}

$processes = @()
$client = $null
Push-Location $repoRoot
try {
    dotnet build HelloContents.sln --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    $apiPort = Get-FreePort
    do { $mockPort = Get-FreePort } while ($mockPort -eq $apiPort)
    $apiUrl = "http://127.0.0.1:$apiPort"
    $mockUrl = "http://127.0.0.1:$mockPort"
    $mockDll = Join-Path $repoRoot 'src/HelloContents.MockDownstream/bin/Debug/net10.0/HelloContents.MockDownstream.dll'
    $apiDll = Join-Path $repoRoot 'src/HelloContents.Api/bin/Debug/net10.0/HelloContents.Api.dll'
    $mockProcess = Start-Process dotnet -ArgumentList @("`"$mockDll`"", '--urls', $mockUrl) -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $logDirectory 'mock.log') -RedirectStandardError (Join-Path $logDirectory 'mock.err.log')
    $processes += $mockProcess
    $apiProcess = Start-Process dotnet -ArgumentList @("`"$apiDll`"", '--urls', $apiUrl,
        "--Downstream:BaseUrl=$mockUrl", '--Frequency:Store=Memory') -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $logDirectory 'api.log') -RedirectStandardError (Join-Path $logDirectory 'api.err.log')
    $processes += $apiProcess
    Wait-Healthy $mockUrl $mockProcess
    Wait-Healthy $apiUrl $apiProcess

    Add-Type -AssemblyName System.Net.Http
    Add-Type -AssemblyName System.IO.Compression
    $client = [System.Net.Http.HttpClient]::new()
    $client.DefaultRequestHeaders.Add('X-Customer-Id', 'demo-user')
    $client.DefaultRequestHeaders.Add('Authorization', 'Bearer demo-token')

    $response = $client.GetAsync("$apiUrl/api/contents?ln_sku=1001").GetAwaiter().GetResult()
    Assert-True ($response.IsSuccessStatusCode) 'Real HTTP JSON request succeeds'
    $json = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    Assert-True ($json.topics.Count -eq 2) 'Response contains two topics'
    Assert-True (($json.topics | ForEach-Object { $_.obligations } | Measure-Object).Count -eq 6) 'All downstream pages are assembled'
    $response.Dispose()

    $client.DefaultRequestHeaders.Add('X-Response-Format', 'xml')
    $xml = [xml]$client.GetStringAsync("$apiUrl/api/contents?ln_sku=1001").GetAwaiter().GetResult()
    Assert-True ($xml.ContentsResponse.LnSku -eq '1001') 'XML response parses'
    $client.DefaultRequestHeaders.Remove('X-Response-Format') | Out-Null

    $client.DefaultRequestHeaders.Add('X-Response-Format', 'csv')
    $bytes = $client.GetByteArrayAsync("$apiUrl/api/contents?ln_sku=1001").GetAwaiter().GetResult()
    $memory = [System.IO.MemoryStream]::new($bytes, $false)
    $archive = [System.IO.Compression.ZipArchive]::new($memory)
    try { Assert-True ($archive.Entries.Count -eq 5) 'Streamed ZIP contains five CSV files' }
    finally { $archive.Dispose(); $memory.Dispose() }
    $client.DefaultRequestHeaders.Remove('X-Response-Format') | Out-Null

    $client.DefaultRequestHeaders.Add('Accept', 'text/event-stream')
    $sse = $client.GetStringAsync("$apiUrl/api/contents?ln_sku=1001").GetAwaiter().GetResult()
    Assert-True (($sse -split 'event: topic').Count -eq 3 -and $sse.Contains('event: complete')) 'SSE contains two topics and completion'
    $client.DefaultRequestHeaders.Remove('Accept') | Out-Null

    $client.DefaultRequestHeaders.Add('X-Demo-Fail-Kind', 'alerts')
    $failure = $client.GetAsync("$apiUrl/api/contents?ln_sku=1001").GetAwaiter().GetResult()
    try { Assert-True ([int]$failure.StatusCode -eq 502) 'Real downstream failure maps to 502' }
    finally { $failure.Dispose() }
    Write-Host "Smoke checks passed. Logs: $logDirectory"
} finally {
    if ($client) { $client.Dispose() }
    foreach ($ownedProcess in $processes) {
        if (!$ownedProcess.HasExited) { Stop-Process -Id $ownedProcess.Id -ErrorAction SilentlyContinue }
        $ownedProcess.Dispose()
    }
    Pop-Location
}
