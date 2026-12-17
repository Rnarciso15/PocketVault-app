[CmdletBinding()]
param([ValidateRange(60, 900)][int] $StartupTimeoutSeconds = 300)

$ErrorActionPreference = 'Stop'
$null = . (Join-Path $PSScriptRoot 'PocketVaultTestEnvironment.Helpers.ps1')
if (-not $IsWindows) { throw 'The WPF test environment requires Windows.' }
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Docker CLI is unavailable; test environment was not created.' }

$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$composeFile = Join-Path $root 'docker-compose.testing.yml'
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$profilesParent = Join-Path $temporaryRoot 'PocketVault-TestProfiles'
$runsParent = Join-Path $temporaryRoot 'PocketVault-TestRuns'
$runId = [guid]::NewGuid().ToString('N')
$profileRoot = Join-Path $profilesParent $runId
$stateRoot = Join-Path $runsParent $runId
$envFile = Join-Path $stateRoot 'compose.env'
$projectName = "pvtest_$runId"
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = ([Net.IPEndPoint]$listener.LocalEndpoint).Port
$listener.Stop()
$secretAlphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!%+=-_'
$passwordBuilder = [Text.StringBuilder]::new()
$required = @('A', 'a', '7', '!')
foreach ($choice in $required) { [void]$passwordBuilder.Append($choice) }
for ($index = $required.Count; $index -lt 40; $index++) {
    [void]$passwordBuilder.Append($secretAlphabet[[Security.Cryptography.RandomNumberGenerator]::GetInt32($secretAlphabet.Length)])
}
for ($index = $passwordBuilder.Length - 1; $index -gt 0; $index--) {
    $swap = [Security.Cryptography.RandomNumberGenerator]::GetInt32($index + 1)
    $temporary = $passwordBuilder[$index]
    $passwordBuilder[$index] = $passwordBuilder[$swap]
    $passwordBuilder[$swap] = $temporary
}
$password = $passwordBuilder.ToString()

function Set-PrivateAcl([string] $Path, [bool] $IsDirectory) {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = Get-Acl -LiteralPath $Path
    $acl.SetAccessRuleProtection($true, $false)
    $inheritance = if ($IsDirectory) {
        [Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit
    } else { [Security.AccessControl.InheritanceFlags]::None }
    $rule = [Security.AccessControl.FileSystemAccessRule]::new(
        $identity,
        [Security.AccessControl.FileSystemRights]::FullControl,
        $inheritance,
        [Security.AccessControl.PropagationFlags]::None,
        [Security.AccessControl.AccessControlType]::Allow)
    $acl.SetAccessRule($rule)
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Invoke-Compose([string[]] $ComposeArguments) {
    $output = @(& docker compose --project-name $projectName --env-file $envFile --file $composeFile @ComposeArguments 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "Docker Compose operation '$($ComposeArguments[0])' failed with exit code $LASTEXITCODE; raw output was suppressed to protect test secrets." }
    return $output
}

try {
    if (-not (Test-Path -LiteralPath $composeFile -PathType Leaf)) { throw 'Testing Compose file is missing.' }
    New-Item -ItemType Directory -Path $profilesParent -Force | Out-Null
    if ((Get-Item -LiteralPath $profilesParent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Temporary profile parent cannot be a symbolic link or junction.' }
    New-Item -ItemType Directory -Path $profileRoot | Out-Null
    New-Item -ItemType Directory -Path $stateRoot | Out-Null
    Set-PrivateAcl $profileRoot $true
    Set-PrivateAcl $stateRoot $true
    "MSSQL_SA_PASSWORD=$password`nPOCKETVAULT_TEST_SQL_PORT=$port`n" | Set-Content -LiteralPath $envFile -Encoding ascii -NoNewline
    Set-PrivateAcl $envFile $false
    $passwordBuilder.Clear() | Out-Null
    $password = $null

    $state = [ordered]@{
        RunId = $runId
        ProjectName = $projectName
        ProfileRoot = $profileRoot
        StateRoot = $stateRoot
        EnvFile = $envFile
        ComposeFile = $composeFile
        RepositoryRoot = $root
        CreatedUtc = [DateTime]::UtcNow.ToString('O')
        SqlPort = $port
        CleanupPending = $false
    }
    $statePath = Join-Path $stateRoot 'state.json'
    $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding utf8

    $null = Invoke-Compose @('up', '--detach', '--wait', '--wait-timeout', $StartupTimeoutSeconds.ToString([Globalization.CultureInfo]::InvariantCulture))
    $containerId = (Invoke-Compose @('ps', '--quiet', 'sqlserver') | Select-Object -First 1).ToString().Trim()
    if ($containerId -notmatch '^[a-f0-9]{12,64}$') { throw 'SQL Server test container could not be identified by its Compose project.' }
    $portsJson = & docker inspect --format '{{json .NetworkSettings.Ports}}' $containerId 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'SQL Server published port inspection failed.' }
    $publishedPorts = ($portsJson | ConvertFrom-Json).'1433/tcp'
    if (@($publishedPorts).Count -ne 1) { throw "SQL Server must have exactly one published port (observed $(@($publishedPorts).Count), mapping '$portsJson')." }
    if ($publishedPorts[0].HostIp -ne '127.0.0.1') { throw "SQL Server published binding is not loopback-only (host '$($publishedPorts[0].HostIp)')." }
    $publishedPort = [int]$publishedPorts[0].HostPort
    if ($publishedPort -ne $port) { throw 'SQL Server published port did not match the run-selected loopback port.' }
    if ($port -lt 1 -or $port -gt 65535) { throw 'Compose returned an invalid SQL port.' }

    $state.SqlPort = $port
    $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding utf8
    [pscustomobject]@{ Status = 'READY'; RunId = $runId; SqlPort = $port } | ConvertTo-Json -Compress
}
catch {
    $cleanupSucceeded = -not (Test-Path -LiteralPath $envFile -PathType Leaf)
    try {
        if (Test-Path -LiteralPath $envFile -PathType Leaf) {
            Assert-PocketVaultComposeResourcesOwned $projectName
            $null = & docker compose --project-name $projectName --env-file $envFile --file $composeFile down --volumes --remove-orphans --timeout 10 2>&1
            $cleanupSucceeded = $LASTEXITCODE -eq 0
        }
    } catch { }
    if ($passwordBuilder.Length -gt 0) { $passwordBuilder.Clear() | Out-Null }
    $password = $null
    if ($cleanupSucceeded) {
        foreach ($path in @($profileRoot, $stateRoot)) {
            if (Test-Path -LiteralPath $path -PathType Container) {
                Assert-NoReparsePointTree $path
                Remove-Item -LiteralPath $path -Recurse -Force
            }
        }
    } elseif (Test-Path -LiteralPath $statePath -PathType Leaf) {
        $state.CleanupPending = $true
        $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding utf8
    }
    throw $_
}
finally {
    if ($passwordBuilder.Length -gt 0) { $passwordBuilder.Clear() | Out-Null }
    $password = $null
}
