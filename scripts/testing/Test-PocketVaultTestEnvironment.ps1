$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$null = . (Join-Path $PSScriptRoot 'PocketVaultTestEnvironment.Helpers.ps1')
$required = @(
    'docker-compose.testing.yml',
    'scripts/testing/Start-PocketVaultTestEnvironment.ps1',
    'scripts/testing/Stop-PocketVaultTestEnvironment.ps1',
    'scripts/testing/PocketVaultTestEnvironment.Helpers.ps1',
    'scripts/testing/Invoke-PocketVaultTestSuite.ps1',
    'scripts/testing/Invoke-PocketVaultWpfUiAutomation.ps1'
)
foreach ($relative in $required) {
    $path = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required isolated test harness file is missing: $relative" }
}

$paths = Get-Content -LiteralPath (Join-Path $root 'src/PocketVault.Core/Persistence/AppDataVaultPaths.cs') -Raw
if ($paths -notmatch 'TestProfileRoot\s+is\s+not\s+null\s+&&\s+ContainsReparsePointBetween' -or $paths -notmatch 'FileAttributes\.ReparsePoint') { throw 'Test-profile persistence must reject reparse points inside the profile path.' }

$compose = Get-Content -LiteralPath (Join-Path $root 'docker-compose.testing.yml') -Raw
if ($compose -notmatch 'image:\s*mcr\.microsoft\.com/mssql/server@sha256:[a-f0-9]{64}') { throw 'SQL Server image must be pinned by digest.' }
if ($compose -notmatch '127\.0\.0\.1:\$\{POCKETVAULT_TEST_SQL_PORT' -or $compose -notmatch 'test-isolated') { throw 'SQL Server must use a run-selected loopback port and a run-owned private network.' }
if ($compose -notmatch 'MSSQL_SA_PASSWORD:\s*\$\{MSSQL_SA_PASSWORD:\?') { throw 'SQL password must come from the generated environment file.' }

$stop = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/Stop-PocketVaultTestEnvironment.ps1') -Raw
if ($stop -notmatch 'docker compose') { throw 'Stop script must use Docker Compose.' }
if ($stop -notmatch '--project-name' -or $stop -notmatch '--file') { throw 'Docker cleanup must scope both the project and compose file.' }
if ($stop -match '(?m)^\s*docker compose\s+down\s+(-v|--volumes)(\s|$)') { throw 'Unscoped Docker volume cleanup is forbidden.' }
if ($stop -notmatch 'Assert-PocketVaultComposeResourcesOwned\s+\$state\.ProjectName') { throw 'Cleanup must validate volume and network ownership before Compose down.' }
$resourceGuard = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/PocketVaultTestEnvironment.Helpers.ps1') -Raw
if ($resourceGuard -notmatch 'volume inspect' -or $resourceGuard -notmatch 'network inspect' -or $resourceGuard -notmatch 'com\.docker\.compose\.volume' -or $resourceGuard -notmatch 'com\.docker\.compose\.network') { throw 'Cleanup must verify Docker resource labels and exact names.' }
if ($resourceGuard -match 'network ls --quiet') { throw 'Network ownership inventory must return names, not IDs.' }
if ($resourceGuard -notmatch 'function Assert-NoReparsePointTree' -or $stop -notmatch 'Assert-NoReparsePointTree\s+\$path') { throw 'Recursive cleanup must reject nested reparse points before deleting a temporary tree.' }

$start = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/Start-PocketVaultTestEnvironment.ps1') -Raw
if ($start -notmatch 'RandomNumberGenerator' -or $start -notmatch 'PocketVault-TestProfiles') { throw 'Start script must generate its secret and isolated profile root.' }
if ($start -notmatch 'Assert-PocketVaultComposeResourcesOwned\s+\$projectName') { throw 'Startup-failure cleanup must validate Compose resource ownership.' }
if ($start -match '(?i)Write-(Host|Output).*MSSQL_SA_PASSWORD|Write-(Host|Output).*connectionstring') { throw 'Start script must not emit credentials or full connection strings.' }

$runner = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/Invoke-PocketVaultTestSuite.ps1') -Raw
if ($runner -notmatch 'POCKETVAULT_TEST_PROFILE_ROOT' -or $runner -notmatch 'POCKETVAULT_TEST_SQL_CONNECTION') { throw 'Runner must configure isolated profile and SQL target only for child test processes.' }
if ([regex]::Matches($runner, 'POCKETVAULT_TEST_POSTGRES\s*=\s*\$null').Count -lt 3) { throw 'Runner must remove externally inherited PostgreSQL test configuration from every child-process category.' }
if ($runner -notmatch 'Timeout' -or $runner -notmatch 'TRX') { throw 'Runner must enforce timeouts and preserve test result files.' }
if ($runner -notmatch '\$rawOut\s*=\s*Join-Path\s+\$stateRoot' -or $runner -notmatch '\$rawErr\s*=\s*Join-Path\s+\$stateRoot') { throw 'Unsanitized child output must stay in the ACL-restricted temporary run directory.' }
if ($runner -notmatch 'Remove-Item\s+-LiteralPath\s+@\(\$rawOut,\s*\$rawErr\)') { throw 'Unsanitized child output must be removed after sanitization.' }
if ($runner -notmatch 'RecordSqlHealth' -or $runner -notmatch 'State\.OOMKilled') { throw 'Runner must record sanitized SQL container health around each phase.' }
if (-not (Test-Path -LiteralPath (Join-Path $root 'tests/PocketVault.IntegrationTests/xunit.runner.json') -PathType Leaf)) { throw 'Integration tests must ship their serialization policy to the test host.' }
if ($runner -notmatch '\$uiOverrides\s*=\s*@\{' -or $runner -match '(?s)\$uiOverrides\s*=\s*@\{[^}]*POCKETVAULT_TEST_SQL_CONNECTION') { throw 'The real WPF process must not inherit disposable SQL administrator credentials.' }
if ($runner -notmatch 'PocketVault\.PerformanceHarness' -or $runner -notmatch "--sizes', '10,500,5000") { throw 'Runner must collect reproducible synthetic performance measurements.' }
if ($runner -notmatch '\$performanceOverrides\s*=\s*@\{' -or $runner -match '(?s)\$performanceOverrides\s*=\s*@\{[^}]*POCKETVAULT_TEST_SQL_CONNECTION\s*=\s*\$sqlConnection') { throw 'The synthetic performance harness must not inherit SQL administrator credentials.' }

$ui = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/Invoke-PocketVaultWpfUiAutomation.ps1') -Raw
if ($ui -notmatch 'UIAutomationClient' -or $ui -notmatch 'POCKETVAULT_TEST_PROFILE_ROOT' -or $ui -notmatch 'syntheticPassword') { throw 'WPF automation must use Windows UI Automation and synthetic credentials in the disposable profile.' }
if ($ui.IndexOf('function Wait-Element', [StringComparison]::Ordinal) -gt $ui.IndexOf("Wait-Element 'PocketVault'", [StringComparison]::Ordinal)) { throw 'WPF UI helper functions must be defined before the first call.' }
if ($ui -notmatch 'ValuePattern' -or $ui -notmatch 'TryGetCurrentPattern') { throw 'Password field automation must use the password control UIA value pattern when available.' }
if ($ui -match 'Find-PocketVaultTrayIcon' -or $ui -match "NameProperty,\s*'PocketVault'.*ControlType.*Button") { throw 'Tray automation must not select a global button by the PocketVault label alone.' }
foreach ($requiredTrayGuard in @('Shell_NotifyIconGetRect', 'GetWindowThreadProcessId', 'Assert-SyntheticProcessIdentity', 'WM_TRAYMOUSEMESSAGE', '0x0205', 'FromHandle', 'ControlType]::MenuItem', 'InvokePattern')) {
    if ($ui -notmatch [regex]::Escape($requiredTrayGuard)) { throw "Real tray automation is missing its process-bound guard or menu interaction: $requiredTrayGuard." }
}
if ($ui -match '\.ExitApplication\s*\(') { throw 'Tray automation must invoke the production menu item, never call the shutdown method directly.' }
if ($runner -notmatch 'Invoke-PocketVaultWpfUiAutomation\.ps1') { throw 'Runner must include the real WPF UI automation phase by default.' }

$junctionId = [guid]::NewGuid().ToString('N')
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$junctionTestRoot = Join-Path $temporaryRoot "pv-reparse-root-$junctionId"
$junctionTarget = Join-Path $temporaryRoot "pv-reparse-target-$junctionId"
$junctionPath = Join-Path $junctionTestRoot 'nested'
New-Item -ItemType Directory -Path $junctionTestRoot | Out-Null
New-Item -ItemType Directory -Path $junctionTarget | Out-Null
Set-Content -LiteralPath (Join-Path $junctionTarget 'synthetic.txt') -Value 'synthetic'
try {
    New-Item -ItemType Junction -Path $junctionPath -Target $junctionTarget | Out-Null
    $reparseRejected = $false
    try { Assert-NoReparsePointTree $junctionTestRoot } catch {
        if ($_.Exception.Message -notmatch 'reparse point') { throw }
        $reparseRejected = $true
    }
    if (-not $reparseRejected) { throw 'Nested junction was not rejected by recursive cleanup guard.' }
    if (-not (Test-Path -LiteralPath (Join-Path $junctionTarget 'synthetic.txt') -PathType Leaf)) { throw 'Nested junction guard changed its target.' }
} finally {
    if (Test-Path -LiteralPath $junctionPath) { Remove-Item -LiteralPath $junctionPath -Force }
    if (Test-Path -LiteralPath $junctionTestRoot) { Remove-Item -LiteralPath $junctionTestRoot -Recurse -Force }
    if (Test-Path -LiteralPath $junctionTarget) { Remove-Item -LiteralPath $junctionTarget -Recurse -Force }
}

Write-Output 'PocketVault test harness safety policy: PASS'
