[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string] $RunId)

$ErrorActionPreference = 'Stop'
$null = . (Join-Path $PSScriptRoot 'PocketVaultTestEnvironment.Helpers.ps1')
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$stateRoot = Join-Path (Join-Path $temporaryRoot 'PocketVault-TestRuns') $RunId
$expectedProfile = Join-Path (Join-Path $temporaryRoot 'PocketVault-TestProfiles') $RunId
$statePath = Join-Path $stateRoot 'state.json'
if (-not (Test-Path -LiteralPath $statePath -PathType Leaf)) { throw 'Run state is missing; refusing cleanup of an unverified target.' }
$state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
if (($state.RunId -cne $RunId) -or ($state.ProjectName -cne "pvtest_$RunId") -or
    ([IO.Path]::GetFullPath($state.StateRoot) -cne [IO.Path]::GetFullPath($stateRoot)) -or
    ([IO.Path]::GetFullPath($state.ProfileRoot) -cne [IO.Path]::GetFullPath($expectedProfile))) {
    throw 'Run state ownership checks failed; refusing cleanup.'
}
if ((-not (Test-Path -LiteralPath $state.EnvFile -PathType Leaf)) -or
    ([IO.Path]::GetFullPath($state.EnvFile) -cne [IO.Path]::GetFullPath((Join-Path $stateRoot 'compose.env'))) -or
    ([IO.Path]::GetFullPath($state.ComposeFile) -cne [IO.Path]::GetFullPath((Join-Path $state.RepositoryRoot 'docker-compose.testing.yml')))) {
    throw 'Environment file or Compose path ownership checks failed; refusing cleanup.'
}

$processFile = Join-Path $stateRoot 'owned-processes.json'
if (Test-Path -LiteralPath $processFile -PathType Leaf) {
    $owned = @(Get-Content -LiteralPath $processFile -Raw | ConvertFrom-Json)
    foreach ($entry in $owned) {
        $process = Get-Process -Id ([int]$entry.Id) -ErrorAction SilentlyContinue
        if ($null -eq $process) { continue }
        $actualPath = $process.MainModule.FileName
        $startUtc = $process.StartTime.ToUniversalTime().ToString('O')
        if ($actualPath -cne $entry.ExecutablePath -or $startUtc -cne $entry.StartedUtc) {
            $process.Dispose()
            throw 'Tracked process identity did not match; refusing to stop it or delete its profile.'
        }
        Stop-Process -Id $process.Id -Force
        if (-not $process.WaitForExit(10000)) {
            $process.Dispose()
            $state.CleanupPending = $true
            $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding utf8
            throw 'Tracked application did not exit before cleanup timeout; test profile was preserved.'
        }
        $process.Dispose()
    }
}

Assert-PocketVaultComposeResourcesOwned $state.ProjectName

if ($PSCmdlet.ShouldProcess("Compose project $($state.ProjectName) and temporary profile $RunId", 'Remove isolated test resources')) {
    $null = & docker compose --project-name $state.ProjectName --env-file $state.EnvFile --file $state.ComposeFile down --volumes --remove-orphans --timeout 10 2>&1
    if ($LASTEXITCODE -ne 0) {
        $state.CleanupPending = $true
        $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding utf8
        throw 'Scoped Docker cleanup failed; profile and environment file were preserved.'
    }

    foreach ($path in @($state.ProfileRoot, $state.StateRoot)) {
        if (-not (Test-Path -LiteralPath $path -PathType Container)) { continue }
        Assert-NoReparsePointTree $path
        Remove-Item -LiteralPath $path -Recurse -Force
    }
    Write-Output "PocketVault disposable test environment $RunId removed."
}
