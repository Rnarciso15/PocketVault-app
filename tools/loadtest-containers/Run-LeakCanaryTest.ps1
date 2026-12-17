# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  Fase F: procura de fugas de segredos. Envia canários únicos por todos os caminhos de autenticação e de erro da API e
  procura-os nos registos do contentor Web (nível Trace). Dados 100 % sintéticos; pilha descartável em rede privada.
#>
[CmdletBinding()]
param([string] $Label = "canary-$(Get-Date -Format 'yyyyMMdd-HHmmss')")
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$root = Join-Path $repo "artifacts\security\canary\$Label"
New-Item -ItemType Directory -Force $root | Out-Null
$composeFiles = @('-f', (Join-Path $here 'docker-compose.loadtest.yml'), '-f', (Join-Path $here 'docker-compose.trace.yml'))
$bytes = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$env:MSSQL_SA_PASSWORD = 'Pv' + ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '') + 'x9!Q'
$env:LOADTEST_OUT = $root
$env:SQL_CPUS = '4'; $env:SQL_MEM = '4g'; $env:SQL_MEMORY_MB = '3072'; $env:WEB_CPUS = '2'; $env:WEB_MEM = '1g'; $env:WEB_SQL_POOL = '100'
$env:K6_CPUS = '2'; $env:K6_MEM = '2g'; $env:RL_GLOBAL = '10000000'; $env:RL_GLOBAL_WRITES = '10000000'; $env:RL_GLOBAL_READS = '10000000'; $env:LOADTEST_POOL_BLOCKING = 'default'
function Dc { & docker compose @composeFiles @args | Out-Host; if ($LASTEXITCODE -ne 0) { throw "docker compose $($args -join ' ') falhou" } }
try {
    try { & docker compose @composeFiles down -v --remove-orphans 2>&1 | Out-Null } catch { }
    Dc build web; Dc up -d --wait sqlserver; Dc up -d --no-deps web
    for ($i = 0; $i -lt 90; $i++) { Start-Sleep -Seconds 2; if (((& docker compose @composeFiles logs web 2>&1) -join "`n") -match 'READY http') { break } }
    & docker compose @composeFiles --profile k6 run --rm --no-deps k6 run --quiet --no-color -e TOTAL=2 -e RECORDS=3 -e LOGIN=1 -e BASE_URL=http://127.0.0.1:8080 /scripts/seed-batch.js | Out-Host
    & docker compose @composeFiles --profile k6 run --rm --no-deps k6 run --no-color -e SEED_FILE=/out/seed.json -e BASE_URL=http://127.0.0.1:8080 /scripts/canary-leak.js | Out-Host
    $seed = Get-Content (Join-Path $root 'seed.json') -Raw | ConvertFrom-Json
    $sensitive = @($seed.loginPassword) + @($seed.accounts | ForEach-Object { $_.session })   # a password e as sessões sintéticas também não podem aparecer nos registos
    $logFile = Join-Path $root 'web.log'
    (& docker compose @composeFiles logs --no-color web 2>&1) | Set-Content $logFile -Encoding utf8
    $log = Get-Content $logFile -Raw
    $canaries = Get-Content (Join-Path $root 'canaries.json') -Raw | ConvertFrom-Json
    $report = @()
    foreach ($c in $canaries) { $report += [pscustomobject]@{ kind = $c.kind; found = ($log.IndexOf($c.value, [StringComparison]::OrdinalIgnoreCase) -ge 0) } }
    $report += [pscustomobject]@{ kind = 'seed-login-password'; found = ($log.IndexOf($seed.loginPassword, [StringComparison]::Ordinal) -ge 0) }
    foreach ($a in $seed.accounts) { $report += [pscustomobject]@{ kind = 'seed-session-token'; found = ($log.IndexOf($a.session, [StringComparison]::Ordinal) -ge 0) } }
    $report | ConvertTo-Json | Set-Content (Join-Path $root 'report.json') -Encoding utf8
    "linhas de registo: $(($log -split "`n").Count); canários procurados: $($report.Count); encontrados: $(@($report | Where-Object found).Count)" | Tee-Object (Join-Path $root 'result.txt') | Out-Host
    if (@($report | Where-Object found).Count -gt 0) { $report | Where-Object found | Format-Table | Out-Host }
} finally {
    Remove-Item (Join-Path $root 'seed.json'), (Join-Path $root 'canaries.json') -ErrorAction SilentlyContinue
    try { & docker compose @composeFiles --profile k6 down -v --remove-orphans 2>&1 | Out-Null } catch { }
}
