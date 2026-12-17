param(
    [Parameter(Mandatory = $true)][string]$PackagePath,
    [ValidateRange(10, 300)][int]$SampleSeconds = 30)

$ErrorActionPreference = 'Stop'
$zip = (Resolve-Path -LiteralPath $PackagePath).Path
$hashSidecar = "$zip.sha256"
if (-not (Test-Path -LiteralPath $hashSidecar -PathType Leaf)) { throw 'The ZIP SHA-256 sidecar is missing.' }
$expectedHash = (Get-Content -LiteralPath $hashSidecar -Raw).Trim().Split(' ')[0]
$actualHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expectedHash.ToLowerInvariant() -ne $actualHash) { throw 'The ZIP does not match its SHA-256 sidecar.' }

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testRoot = Join-Path $tempRoot "PocketVault-MonsterASP-Smoke-$([guid]::NewGuid().ToString('N'))"
$siteRoot = Join-Path $testRoot 'site'
$localData = Join-Path $testRoot 'local-data'
$appData = Join-Path $testRoot 'roaming-data'
New-Item -ItemType Directory -Path $siteRoot, $localData, $appData -Force | Out-Null

$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = ([Net.IPEndPoint]$listener.LocalEndpoint).Port
$listener.Stop()
$baseUrl = "http://127.0.0.1:$port"
$process = $null
$httpClient = $null
$logPath = Join-Path $testRoot 'host.log'
$memorySamples = [Collections.Generic.List[long]]::new()
$workingSetSamples = [Collections.Generic.List[long]]::new()
$checks = [Collections.Generic.List[string]]::new()

try {
    Expand-Archive -LiteralPath $zip -DestinationPath $siteRoot
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $start.ArgumentList.Add((Join-Path $siteRoot 'PocketVault.Web.dll'))
    $start.ArgumentList.Add('--urls')
    $start.ArgumentList.Add($baseUrl)
    $start.WorkingDirectory = $siteRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(?i:ASPNETCORE_|DOTNET_|POCKETVAULT_|ConnectionStrings__|VaultReplica__|PocketVault__)') {
            $null = $start.Environment.Remove($key)
        }
    }
    $start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $start.Environment['DOTNET_ENVIRONMENT'] = 'Development'
    $start.Environment['ASPNETCORE_URLS'] = $baseUrl
    $start.Environment['ConnectionStrings__PocketVaultAuth'] = ''
    $start.Environment['APPDATA'] = $appData
    $start.Environment['LOCALAPPDATA'] = $localData

    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $httpClient = [Net.Http.HttpClient]::new($handler)
    $httpClient.BaseAddress = [Uri]::new($baseUrl)
    $ready = $false
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    while ([DateTime]::UtcNow -lt $deadline -and -not $ready) {
        if ($process.HasExited) { throw 'The extracted application exited before becoming ready.' }
        try {
            $response = $httpClient.GetAsync('/health/live').GetAwaiter().GetResult()
            $ready = [int]$response.StatusCode -eq 204
            $response.Dispose()
        }
        catch { Start-Sleep -Milliseconds 250 }
    }
    if (-not $ready) { throw 'The extracted application did not become ready within 45 seconds.' }
    $checks.Add('GET /health/live -> 204')

    $routeExpectations = @(
        @{ Path = '/'; Status = 200 },
        @{ Path = '/en/'; Status = 200 },
        @{ Path = '/app'; Status = 302 },
        @{ Path = '/login'; Status = 200 },
        @{ Path = '/vault'; Status = 302 },
        @{ Path = '/health/ready'; Status = 204 })
    foreach ($expectation in $routeExpectations) {
        $response = $httpClient.GetAsync($expectation.Path).GetAwaiter().GetResult()
        if ([int]$response.StatusCode -ne $expectation.Status) {
            $observedStatus = [int]$response.StatusCode
            $response.Dispose()
            throw "Route smoke check failed for $($expectation.Path): HTTP $observedStatus."
        }
        $checks.Add("GET $($expectation.Path) -> $($expectation.Status)")
        $response.Dispose()
    }

    $landingResponse = $httpClient.GetAsync('/').GetAwaiter().GetResult()
    $landingContent = $landingResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $cspValues = [string[]]@()
    $null = $landingResponse.Headers.TryGetValues('Content-Security-Policy', [ref]$cspValues)
    $csp = $cspValues -join ' '
    if (-not $csp -or $csp -notmatch "script-src 'self'") { throw 'The landing response is missing its restrictive CSP header.' }
    if ($csp -match "'unsafe-inline'|'unsafe-eval'") { throw 'The landing response CSP contains a forbidden relaxation.' }
    if ($landingContent -notmatch 'default-src ''none''') { throw 'The landing document lost its static CSP meta policy.' }
    $landingResponse.Dispose()
    $checks.Add('Landing response: enforcing header and meta CSP present')

    $sampleUntil = [DateTime]::UtcNow.AddSeconds($SampleSeconds)
    while ([DateTime]::UtcNow -lt $sampleUntil) {
        foreach ($path in @('/', '/en/', '/health/live', '/health/ready')) {
            $response = $httpClient.GetAsync($path).GetAwaiter().GetResult()
            $response.Dispose()
        }
        $process.Refresh()
        $memorySamples.Add([long]$process.PrivateMemorySize64)
        $workingSetSamples.Add([long]$process.WorkingSet64)
        Start-Sleep -Milliseconds 500
    }

    $report = [ordered]@{
        Measurement = 'Local extracted-package process; not MonsterASP IIS'
        Package = (Split-Path $zip -Leaf)
        PackageSha256 = $actualHash
        Runtime = [Runtime.InteropServices.RuntimeInformation]::FrameworkDescription
        OperatingSystem = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        SampleSeconds = $SampleSeconds
        RequestPattern = 'Repeated GET /, /en/, /health/live and /health/ready'
        Checks = @($checks)
        Samples = $memorySamples.Count
        PeakPrivateBytes = ($memorySamples | Measure-Object -Maximum).Maximum
        PeakWorkingSetBytes = ($workingSetSamples | Measure-Object -Maximum).Maximum
        MonsterAsp256MbCompliance = 'Not verified; requires host panel measurement'
    }
    $reportPath = Join-Path (Split-Path $zip -Parent) 'local-smoke-memory-report.json'
    $report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $reportPath -Encoding utf8NoBOM
    [pscustomobject]$report | Format-List
    Write-Host "ReportPath: $reportPath"
}
finally {
    if ($process -and -not $process.HasExited) {
        $process.Kill($true)
        $process.WaitForExit(10000) | Out-Null
    }
    if ($process) { $process.Dispose() }
    if ($httpClient) { $httpClient.Dispose() }
    $fullTestRoot = [IO.Path]::GetFullPath($testRoot)
    if (-not $fullTestRoot.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing to remove a smoke-test directory outside the temporary directory.'
    }
    Remove-Item -LiteralPath $fullTestRoot -Recurse -Force
}
