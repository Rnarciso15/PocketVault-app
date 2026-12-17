[CmdletBinding()]
param(
    [ValidateRange(300, 7200)][int] $TestTimeoutSeconds = 3600,
    [switch] $SkipUiAutomation
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$run = (& (Join-Path $PSScriptRoot 'Start-PocketVaultTestEnvironment.ps1') | ConvertFrom-Json)
if ($run.Status -ne 'READY' -or $run.RunId -notmatch '^[a-f0-9]{32}$' -or $run.SqlPort -lt 1) {
    throw 'Disposable environment did not return a valid run identifier and loopback SQL port.'
}

try {
$temporaryRoot = [IO.Path]::GetTempPath()
$stateRoot = Join-Path (Join-Path $temporaryRoot 'PocketVault-TestRuns') $run.RunId
$statePath = Join-Path $stateRoot 'state.json'
$state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
$envText = Get-Content -LiteralPath $state.EnvFile -Raw
if ($envText -notmatch '(?m)^MSSQL_SA_PASSWORD=([^\r\n]+)$') { throw 'Generated SQL password is missing from the private environment file.' }
$sqlPassword = $Matches[1]
$sqlConnection = "Server=127.0.0.1,$($run.SqlPort);Database=master;User ID=sa;Password=$sqlPassword;Encrypt=True;TrustServerCertificate=True;Persist Security Info=False"
$outputRoot = Join-Path $root (Join-Path 'artifacts/testing' $run.RunId)
$trxRoot = Join-Path $outputRoot 'trx'
New-Item -ItemType Directory -Path $trxRoot -Force | Out-Null
$processFile = Join-Path $stateRoot 'owned-processes.json'
@() | ConvertTo-Json | Set-Content -LiteralPath $processFile -Encoding utf8

$overrides = @{
    POCKETVAULT_TEST_PROFILE_ROOT = $state.ProfileRoot
    POCKETVAULT_TEST_SQL_CONNECTION = $sqlConnection
    POCKETVAULT_TEST_SQL_PORT = [string]$run.SqlPort
    POCKETVAULT_TEST_SQL_RUN_ID = $run.RunId
    POCKETVAULT_TEST_PROCESS_TRACKING_FILE = $processFile
    POCKETVAULT_TEST_RUN_ID = $run.RunId
    POCKETVAULT_TEST_POSTGRES = $null
    POCKETVAULT_DIAGNOSTIC_EXTENSION_ID = $null
    PocketVaultAuth_ConnectionStrings__PocketVaultAuth = $null
    ASPNETCORE_ENVIRONMENT = $null
    DOTNET_ENVIRONMENT = $null
}
$results = [Collections.Generic.List[object]]::new()
$failed = $false
$startedUtc = [DateTime]::UtcNow

function ConvertTo-WindowsArgument([string] $Value) {
    $builder = [Text.StringBuilder]::new()
    [void]$builder.Append([char]34)
    $slashes = 0
    foreach ($character in $Value.ToCharArray()) {
        if ($character -eq [char]92) { $slashes++; continue }
        if ($character -eq [char]34) {
            [void]$builder.Append([char]92, (2 * $slashes) + 1)
            [void]$builder.Append([char]34)
            $slashes = 0
            continue
        }
        if ($slashes -gt 0) { [void]$builder.Append([char]92, $slashes); $slashes = 0 }
        [void]$builder.Append($character)
    }
    if ($slashes -gt 0) { [void]$builder.Append([char]92, 2 * $slashes) }
    [void]$builder.Append([char]34)
    return $builder.ToString()
}

function Invoke-LoggedProcess([string] $FileName, [string[]] $Arguments, [string] $Name, [int] $TimeoutSeconds, [hashtable] $Environment) {
    # Saídas não sanitizadas podem conter valores de ambiente/diagnóstico; guardá-las apenas
    # na pasta TEMP com ACL restrita e removê-las assim que forem redigidas.
    $rawOut = Join-Path $stateRoot "$Name.stdout.raw"
    $rawErr = Join-Path $stateRoot "$Name.stderr.raw"
    $safeOut = Join-Path $outputRoot "$Name.log"
    $originalEnvironment = @{}
    foreach ($envKey in $Environment.Keys) {
        $originalEnvironment[$envKey] = [Environment]::GetEnvironmentVariable($envKey, 'Process')
        [Environment]::SetEnvironmentVariable($envKey, $(if ($null -eq $Environment[$envKey]) { $null } else { [string]$Environment[$envKey] }), 'Process')
    }
    $argumentLine = ($Arguments | ForEach-Object { ConvertTo-WindowsArgument ([string]$_) }) -join ' '
    $clock = [Diagnostics.Stopwatch]::StartNew()
    try {
        $process = Start-Process -FilePath $FileName -ArgumentList $argumentLine -WorkingDirectory $root -NoNewWindow -PassThru `
            -RedirectStandardOutput $rawOut -RedirectStandardError $rawErr
    } finally {
        foreach ($envKey in $Environment.Keys) {
            [Environment]::SetEnvironmentVariable($envKey, $originalEnvironment[$envKey], 'Process')
        }
    }
    $exited = $process.WaitForExit($TimeoutSeconds * 1000)
    if (-not $exited) { try { $process.Kill($true) } catch { }; $process.WaitForExit() }
    $clock.Stop()
    $stdout = if (Test-Path -LiteralPath $rawOut -PathType Leaf) { Get-Content -LiteralPath $rawOut -Raw } else { '' }
    $stderr = if (Test-Path -LiteralPath $rawErr -PathType Leaf) { Get-Content -LiteralPath $rawErr -Raw } else { '' }
    $combined = "$stdout`n$stderr"
    $safe = $combined.Replace($sqlPassword, '[REDACTED]')
    $safe = $safe.Replace($root, '[REPOSITORY]')
    $safe = $safe.Replace($temporaryRoot, '[TEMP]')
    $safe = [regex]::Replace($safe, '(?i)(Password\s*=\s*)[^;\s]+', '$1[REDACTED]')
    $safe = [regex]::Replace($safe, '(?i)(POCKETVAULT_TEST_SQL_CONNECTION\s*[=:]\s*)[^\r\n]+', '$1[REDACTED]')
    Set-Content -LiteralPath $safeOut -Value $safe -Encoding utf8
    Remove-Item -LiteralPath @($rawOut, $rawErr) -Force -ErrorAction SilentlyContinue
    $exitCode = if ($exited) { $process.ExitCode } else { 124 }
    $process.Dispose()
    [pscustomobject]@{ Name = $Name; File = [IO.Path]::GetRelativePath($root, $safeOut); ExitCode = $exitCode; DurationSeconds = [math]::Round($clock.Elapsed.TotalSeconds, 2); TimedOut = -not $exited }
}

function RecordSqlHealth([string] $Phase, [string] $Moment) {
    $safe = [Collections.Generic.List[object]]::new()
    try {
        $ids = @(& docker ps --all --quiet --filter "label=com.docker.compose.project=$($run.RunId -replace '^', 'pvtest_')" 2>$null)
        if ($LASTEXITCODE -ne 0) { throw 'Docker inspection failed.' }
        foreach ($id in $ids) {
            if ($id -notmatch '^[a-f0-9]{12,64}$') { continue }
            $owner = (& docker inspect --format '{{ index .Config.Labels "com.docker.compose.project" }}' $id 2>$null).Trim()
            if ($LASTEXITCODE -ne 0 -or $owner -cne "pvtest_$($run.RunId)") { continue }
            $state = (& docker inspect --format '{{.State.Status}}|{{.State.ExitCode}}|{{.State.OOMKilled}}|{{.State.Error}}|{{if .State.Health}}{{.State.Health.Status}}{{else}}no-health{{end}}|{{.RestartCount}}' $id 2>$null).Trim()
            if ($LASTEXITCODE -eq 0) { $safe.Add([pscustomobject]@{ ContainerId = $id.Substring(0, 12); State = $state }) }
        }
        if ($safe.Count -eq 0) { $safe.Add([pscustomobject]@{ ContainerId = $null; State = 'NO_OWNED_CONTAINER' }) }
    } catch {
        $safe.Clear()
        $safe.Add([pscustomobject]@{ ContainerId = $null; State = 'INSPECTION_UNAVAILABLE' })
    }
    foreach ($item in $safe) {
        Add-Content -LiteralPath (Join-Path $outputRoot 'sql-health.log') -Value ("{0:o} phase={1} moment={2} container={3} state={4}" -f [DateTime]::UtcNow, $Phase, $Moment, $item.ContainerId, $item.State) -Encoding utf8
    }
}

    $phases = @(
        @{ Name = 'restore'; Arguments = @('restore', 'PocketVault.slnx') },
        @{ Name = 'build-release'; Arguments = @('build', 'PocketVault.slnx', '--configuration', 'Release', '-m:1', '--no-restore') },
        @{ Name = 'unit'; Arguments = @('test', 'tests/PocketVault.UnitTests/PocketVault.UnitTests.csproj', '--configuration', 'Release', '--no-build', '-m:1', '--logger', 'trx;LogFileName=unit.trx', '--results-directory', $trxRoot) },
        @{ Name = 'integration'; Arguments = @('test', 'tests/PocketVault.IntegrationTests/PocketVault.IntegrationTests.csproj', '--configuration', 'Release', '--no-build', '-m:1', '--logger', 'trx;LogFileName=integration.trx', '--results-directory', $trxRoot) },
        @{ Name = 'web-integration'; Arguments = @('test', 'tests/PocketVault.Web.IntegrationTests/PocketVault.Web.IntegrationTests.csproj', '--configuration', 'Release', '--no-build', '-m:1', '--logger', 'trx;LogFileName=web-integration.trx', '--results-directory', $trxRoot) }
    )
    if (-not $SkipUiAutomation) {
        $phases += @{ Name = 'ui-automation'; Script = Join-Path $PSScriptRoot 'Invoke-PocketVaultWpfUiAutomation.ps1' }
    }
    $phases += @(
        @{ Name = 'performance-build'; Arguments = @('build', 'tools/PocketVault.PerformanceHarness/PocketVault.PerformanceHarness.csproj', '--configuration', 'Release', '-m:1') },
        @{ Name = 'performance'; Arguments = @('run', '--project', 'tools/PocketVault.PerformanceHarness/PocketVault.PerformanceHarness.csproj', '--configuration', 'Release', '--no-build', '--', '--target', 'local', '--sizes', '10,500,5000') }
    )

    foreach ($phase in $phases) {
        $timeout = if ($phase.Name -in @('restore', 'build-release')) { [math]::Min($TestTimeoutSeconds, 1800) } else { $TestTimeoutSeconds }
        RecordSqlHealth $phase.Name 'before'
        if ($phase.Script) {
            $uiOverrides = @{
                POCKETVAULT_TEST_PROFILE_ROOT = $state.ProfileRoot
                POCKETVAULT_TEST_PROCESS_TRACKING_FILE = $processFile
                POCKETVAULT_TEST_RUN_ID = $run.RunId
                POCKETVAULT_TEST_POSTGRES = $null
                POCKETVAULT_DIAGNOSTIC_EXTENSION_ID = $null
            }
            $result = Invoke-LoggedProcess 'pwsh' @('-NoProfile', '-File', $phase.Script, '-AppPath', (Join-Path $root 'src/PocketVault.App/bin/Release/net10.0-windows/PocketVault.App.exe')) $phase.Name $timeout $uiOverrides
        } elseif ($phase.Name -in @('performance-build', 'performance')) {
            $performanceOverrides = @{
                POCKETVAULT_TEST_PROFILE_ROOT = $null
                POCKETVAULT_TEST_SQL_CONNECTION = $null
                POCKETVAULT_TEST_SQL_PORT = $null
                POCKETVAULT_TEST_POSTGRES = $null
                POCKETVAULT_TEST_PROCESS_TRACKING_FILE = $null
                POCKETVAULT_TEST_RUN_ID = $null
                POCKETVAULT_DIAGNOSTIC_EXTENSION_ID = $null
                PocketVaultAuth_ConnectionStrings__PocketVaultAuth = $null
            }
            $result = Invoke-LoggedProcess 'dotnet' $phase.Arguments $phase.Name $timeout $performanceOverrides
        } else {
            $result = Invoke-LoggedProcess 'dotnet' $phase.Arguments $phase.Name $timeout $overrides
        }
        RecordSqlHealth $phase.Name 'after'
        $trx = Get-ChildItem -LiteralPath $trxRoot -Filter "$($phase.Name).trx" -File -ErrorAction SilentlyContinue | Select-Object -First 1
        $testSummary = $null
        if ($trx) {
            try {
                $trxText = Get-Content -LiteralPath $trx.FullName -Raw
                $trxText = $trxText.Replace($sqlPassword, '[REDACTED]')
                $trxText = [regex]::Replace($trxText, '(?i)(Password\s*=\s*)[^;\s"<]+', '$1[REDACTED]')
                $trxText = [regex]::Replace($trxText, '(?i)(POCKETVAULT_TEST_SQL_CONNECTION\s*[=:]\s*)[^\r\n"<]+', '$1[REDACTED]')
                Set-Content -LiteralPath $trx.FullName -Value $trxText -Encoding utf8
                [xml]$trxXml = $trxText
                $counters = $trxXml.SelectSingleNode("//*[local-name()='ResultSummary']/*[local-name()='Counters']")
                if ($counters) {
                    $testSummary = [ordered]@{ Total = $counters.total; Passed = $counters.passed; Failed = $counters.failed; NotExecuted = $counters.notExecuted }
                }
            } catch { $testSummary = 'TRX parse failed' }
        }
        $result | Add-Member -NotePropertyName TestSummary -NotePropertyValue $testSummary
        $results.Add($result)
        if ($result.ExitCode -ne 0) {
            $failed = $true
            if ($phase.Name -in @('restore', 'build-release', 'performance-build')) { break }
        }
    }

    $summary = [ordered]@{
        RunId = $run.RunId
        StartedUtc = $startedUtc.ToString('O')
        FinishedUtc = [DateTime]::UtcNow.ToString('O')
        Status = if ($failed) { 'FAILED_OR_TIMED_OUT' } else { 'COMPLETED' }
        SqlServerImageDigest = 'sha256:fa0dcf206087759fe6dad4cc02bfa88d97439085e548fbca9039330519c0cf1d'
        SqlPort = $run.SqlPort
        Results = @($results)
        OutputRoot = "artifacts/testing/$($run.RunId)"
    }
    $summary | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $outputRoot 'summary.json') -Encoding utf8
    $summary | ConvertTo-Json -Depth 7
}
finally {
    $sqlPassword = $null
    $sqlConnection = $null
    & (Join-Path $PSScriptRoot 'Stop-PocketVaultTestEnvironment.ps1') -RunId $run.RunId | Out-Null
}

if ($failed) { exit 1 }
