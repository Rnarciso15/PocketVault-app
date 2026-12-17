$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$workflowPath = Join-Path $repositoryRoot '.github\workflows\security-checks.yml'
$workflow = Get-Content -LiteralPath $workflowPath -Raw

$scanCommand = ($workflow -split "`r?`n" | Where-Object { $_ -match '^\s*\./gitleaks git' } | Select-Object -First 1).Trim()

if (-not $scanCommand) {
    throw 'O workflow deve executar a análise Gitleaks do histórico completo.'
}

foreach ($requiredArgument in @('--log-opts="--all"', '--gitleaks-ignore-path .gitleaksignore', '--redact=100')) {
    if (-not $scanCommand.Contains($requiredArgument)) {
        throw "O comando Gitleaks deve preservar '$requiredArgument' para manter o âmbito e proteger os logs."
    }
}

$ignorePath = Join-Path $repositoryRoot '.gitleaksignore'
$ignoreFingerprints = Get-Content -LiteralPath $ignorePath | Where-Object { $_ -match '^[0-9a-f]{40}:.+:[a-z0-9-]+:\d+$' }
$migrationFingerprint = '82395147653cf609350bef6f8b3f740ebe4c3883:tests/PocketVault.Web.IntegrationTests/ProductionLegacyMigrationRehearsalTests.cs:generic-api-key:29'
if ($ignoreFingerprints.Count -ne 26 -or $ignoreFingerprints -cnotcontains $migrationFingerprint) {
    throw 'A lista Gitleaks deve limitar as exceções aos fingerprints históricos revistos.'
}

Write-Output 'Política de segurança do workflow validada.'
exit 0
