# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  DAST e fuzzing da API Web (Schemathesis + OWASP ZAP) contra o host de teste em contentores, com dados 100 % sintéticos.
.DESCRIPTION
  Sobe a pilha descartável (rede privada, nenhuma porta publicada), semeia duas contas sintéticas, obtém o OpenAPI gerado das
  rotas reais (/__openapi/v1.json, só loopback) e corre os scanners em contentores que partilham o espaço de rede do Web
  (loopback). Resultados em artifacts\security\api-scan\<Label>. A palavra-passe do sa é gerada por execução e vive só na memória.
#>
[CmdletBinding()]
param([string] $Label = "scan-$(Get-Date -Format 'yyyyMMdd-HHmmss')", [int] $ZapMinutes = 8, [int] $SchemathesisMaxExamples = 25, [switch] $KeepStack)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$root = Join-Path $repo "artifacts\security\api-scan\$Label"
New-Item -ItemType Directory -Force $root | Out-Null
$composeFiles = @('-f', (Join-Path $here 'docker-compose.loadtest.yml'))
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
    $seed = Get-Content (Join-Path $root 'seed.json') -Raw | ConvertFrom-Json
    $cookie = "__Host-PocketVault-Session=$($seed.accounts[0].session)"
    $net = 'container:pvload-web-1'
    & docker run --rm --network $net -v "${root}:/out" curlimages/curl:latest -sf http://127.0.0.1:8080/__openapi/v1.json -o /out/openapi.json
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível obter o OpenAPI.' }
    Write-Host "OpenAPI obtido ($((Get-Item (Join-Path $root 'openapi.json')).Length) bytes)"
    # Schemathesis: fuzzing guiado pelo esquema; o que interessa são 5xx, violações do esquema e respostas inesperadas.
    & docker run --rm --network $net -v "${root}:/out" schemathesis/schemathesis:stable run /out/openapi.json --url http://127.0.0.1:8080 `
        --header "Cookie: $cookie" --checks not_a_server_error,response_schema_conformance,status_code_conformance --max-examples $SchemathesisMaxExamples `
        --workers 2 --report junit --report-dir /out/schemathesis 2>&1 | Tee-Object (Join-Path $root 'schemathesis.log') | Select-Object -Last 60 | Out-Host
    # ZAP API scan (imagem oficial); o cookie sintético entra por substituição de cabeçalho.
    & docker run --rm --network $net -v "${root}:/zap/wrk:rw" ghcr.io/zaproxy/zaproxy:stable zap-api-scan.py -t /zap/wrk/openapi.json -f openapi -O http://127.0.0.1:8080 `
        -r zap-report.html -J zap-report.json -T $ZapMinutes -I -z "-config replacer.full_list(0).description=session -config replacer.full_list(0).enabled=true -config replacer.full_list(0).matchtype=REQ_HEADER -config replacer.full_list(0).matchstr=Cookie -config replacer.full_list(0).replacement=$cookie" 2>&1 |
        Tee-Object (Join-Path $root 'zap.log') | Select-Object -Last 40 | Out-Host
} finally {
    Remove-Item (Join-Path $root 'seed.json') -ErrorAction SilentlyContinue   # sessões e password sintéticas: não ficam em disco
    if (-not $KeepStack) { try { & docker compose @composeFiles --profile k6 down -v --remove-orphans 2>&1 | Out-Null } catch { } }
}
