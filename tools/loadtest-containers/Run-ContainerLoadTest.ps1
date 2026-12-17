# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  Teste de escala do PocketVault.Web em contentores (SQL Server + Web + k6), com dados 100 % sintéticos.
.DESCRIPTION
  Sobe uma pilha descartável (rede privada, nenhuma porta publicada), semeia contas sintéticas e corre, em sequência e
  na mesma pilha, o cenário de modelo aberto web-scale-load.js para cada valor de «Users» (utilizadores ligados; ritmo =
  Users / ThinkSeconds pedidos/s). No fim de cada patamar verifica as invariantes de quota/reservas/leases; recolhe
  CPU e memória dos contentores e destrói tudo (-KeepStack para inspecionar).
  A palavra-passe do sa é gerada por execução, vive só neste processo e nunca é escrita em ficheiros.
  Resultados em artifacts\loadtest\<Label>\u<Users> (ignorado pelo Git).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string[]] $Users,
    [int] $ThinkSeconds = 60,
    [int] $Accounts = 0,
    [int] $RecordsPerVault = 4,
    [string] $Ramp = '60s',
    [string] $Hold = '3m',
    [double] $WebCpus = 2,
    [string] $WebMem = '512m',
    [double] $SqlCpus = 4,
    [string] $SqlMem = '4g',
    [int] $SqlMemoryMb = 3072,
    [int] $WebSqlPool = 100,
    [int] $K6Cpus = 6,
    [string] $K6Mem = '8g',
    [int] $MaxVus = 4000,
    [switch] $DefaultRateLimits,
    [switch] $KeepStack,
    [switch] $Profile,
    [ValidateSet('users','login')] [string] $Scenario = 'users',
    [ValidateSet('many','one')] [string] $Origins = 'many',
    [string] $LoginDuration = '60s',
    [int] $BystanderRate = 20,
    [switch] $Chaos,
    [ValidateSet('default','never')] [string] $PoolBlocking = 'default',
    [string] $Label
)
$ErrorActionPreference = 'Stop'
# -File entrega "100,3000" como um só texto: normaliza para uma lista de inteiros.
$Users = @(($Users -join ',') -split '[,; ]+' | Where-Object { $_ } | ForEach-Object { [int]$_ })
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$compose = Join-Path $here 'docker-compose.loadtest.yml'
$composeFiles = @('-f', $compose)
if ($Profile) { $composeFiles += @('-f', (Join-Path $here 'docker-compose.profile.yml')) }
if ($Chaos) { $composeFiles += @('-f', (Join-Path $here 'docker-compose.chaos.yml')) }
if ($Scenario -eq 'login' -and $Origins -eq 'many') { $composeFiles += @('-f', (Join-Path $here 'docker-compose.login.yml')) }
if (-not $Label) { $Label = "run-$(Get-Date -Format 'yyyyMMdd-HHmmss')" }
$root = Join-Path $repo "artifacts\loadtest\$Label"
New-Item -ItemType Directory -Force $root | Out-Null

$maxRate = [math]::Max(1, [math]::Round(($Users | Measure-Object -Maximum).Maximum / $ThinkSeconds))
# Cenário login: os patamares são inícios de sessão por MINUTO; bastam algumas centenas de contas (emails distintos).
if ($Scenario -eq 'login' -and $Accounts -le 0) { $Accounts = 400 }
if ($Accounts -le 0) { $Accounts = [int][math]::Min(12000, [math]::Max(100, [math]::Ceiling($maxRate / 0.3))) }

# Palavra-passe do sa só em memória (ambiente deste processo), com a complexidade exigida pelo SQL Server.
$bytes = New-Object byte[] 24
[Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$env:MSSQL_SA_PASSWORD = 'Pv' + ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '') + 'x9!Q'
$env:LOADTEST_OUT = $root
$env:LOADTEST_POOL_BLOCKING = $PoolBlocking
$env:SQL_CPUS = "$SqlCpus"; $env:SQL_MEM = $SqlMem; $env:SQL_MEMORY_MB = "$SqlMemoryMb"
$env:WEB_CPUS = "$WebCpus"; $env:WEB_MEM = $WebMem; $env:WEB_SQL_POOL = "$WebSqlPool"
$env:K6_CPUS = "$K6Cpus"; $env:K6_MEM = $K6Mem
if (-not $DefaultRateLimits) { $env:RL_GLOBAL = '10000000'; $env:RL_GLOBAL_WRITES = '10000000'; $env:RL_GLOBAL_READS = '10000000' }
else { $env:RL_GLOBAL = '1200'; $env:RL_GLOBAL_WRITES = '6000'; $env:RL_GLOBAL_READS = '6000' }

function Dc { & docker compose @composeFiles @args | Out-Host; if ($LASTEXITCODE -ne 0) { throw "docker compose $($args -join ' ') falhou ($LASTEXITCODE)" } }
function K6 {
    param([string[]] $K6Args)
    & docker compose @composeFiles --profile k6 run --rm --no-deps k6 $K6Args[0] --quiet --no-color @($K6Args | Select-Object -Skip 1) | Out-Host
    return $LASTEXITCODE
}

[ordered]@{
    label = $Label; tiers = $Users; thinkSeconds = $ThinkSeconds; accounts = $Accounts; recordsPerVault = $RecordsPerVault
    web = @{ cpus = $WebCpus; mem = $WebMem; sqlPool = $WebSqlPool }; sql = @{ cpus = $SqlCpus; mem = $SqlMem; memoryLimitMb = $SqlMemoryMb }
    k6 = @{ cpus = $K6Cpus; mem = $K6Mem; maxVus = $MaxVus }; ramp = $Ramp; hold = $Hold
    rateLimits = $(if ($DefaultRateLimits) { 'defaults (globais 1200/6000/6000 por minuto)' } else { 'tetos globais elevados a 10 000 000/min (limites por conta e por origem intactos)' })
    startedUtc = (Get-Date).ToUniversalTime().ToString('o')
} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $root 'config.json') -Encoding utf8

$sampler = $null
try {
    Write-Host "== $Label : patamares $($Users -join ', '), $Accounts contas, web $WebCpus CPU / $WebMem =="
    try { & docker compose @composeFiles down -v --remove-orphans 2>&1 | Out-Null } catch { }
    Dc build web
    Dc up -d --wait sqlserver
    if ($Chaos) {
        # Toxiproxy entre o Web e o SQL Server: o proxy «sql» escuta em 1433 e encaminha para o IP real do SQL Server.
        Dc up -d --no-deps toxiproxy
        $sqlIp = (& docker inspect "pvload-sqlserver-1" --format '{{range .NetworkSettings.Networks}}{{.IPAddress}} {{end}}').Trim().Split(' ')[0]
        for ($i = 0; $i -lt 30; $i++) { & docker compose @composeFiles exec -T toxiproxy /toxiproxy-cli list 2>$null | Out-Null; if ($LASTEXITCODE -eq 0) { break }; Start-Sleep -Seconds 1 }
        & docker compose @composeFiles exec -T toxiproxy /toxiproxy-cli create --listen 0.0.0.0:1433 --upstream "${sqlIp}:1433" sql | Out-Host
    }
    Dc up -d --no-deps web
    if ($Profile) { Dc build profiler; Dc up -d --no-deps profiler }
    $ready = $false
    for ($i = 0; $i -lt 90 -and -not $ready; $i++) {
        Start-Sleep -Seconds 2
        $log = (& docker compose @composeFiles logs web 2>&1) -join "`n"
        if ($log -match 'READY http') { $ready = $true }
        elseif ($log -match 'RECUSADO') { throw "O host de carga recusou arrancar: $(($log -split "`n" | Select-String RECUSADO | Select-Object -Last 1))" }
    }
    if (-not $ready) { throw 'O host Web não ficou pronto em 3 minutos.' }

    $seedStart = Get-Date
    $code = K6 @('run', '-e', "TOTAL=$Accounts", '-e', 'BATCH=250', '-e', "RECORDS=$RecordsPerVault", '-e', "LOGIN=$(if ($Scenario -eq 'login') { 1 } else { 0 })", '-e', 'BASE_URL=http://127.0.0.1:8080', '/scripts/seed-batch.js')
    if ($code -ne 0) { throw "A semente falhou (k6 $code)." }
    $seedSeconds = [math]::Round(((Get-Date) - $seedStart).TotalSeconds)
    Write-Host "semente: $Accounts contas em $seedSeconds s"

    # Amostrador de recursos dos contentores em segundo plano.
    $statsFile = Join-Path $root 'docker-stats.csv'
    'utc,container,cpu_pct,mem_usage,mem_pct,net_io,block_io,pids' | Set-Content $statsFile -Encoding utf8
    $sampler = Start-Job -ArgumentList $statsFile -ScriptBlock {
        param($file)
        while ($true) {
            $lines = & docker stats --no-stream --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}},{{.MemPerc}},{{.NetIO}},{{.BlockIO}},{{.PIDs}}' 2>$null
            $now = (Get-Date).ToUniversalTime().ToString('o')
            foreach ($l in $lines) { if ($l -like 'pvload-*') { Add-Content $file "$now,$l" } }
            Start-Sleep -Seconds 3
        }
    }

    $results = @()
    foreach ($tier in $Users) {
        $rate = [math]::Max(1, [math]::Round($tier / $ThinkSeconds))
        $tierDir = "u$tier"
        New-Item -ItemType Directory -Force (Join-Path $root $tierDir) | Out-Null
        $preVus = [int][math]::Min($MaxVus, [math]::Max(100, $rate / 4))
        Write-Host "-- patamar $tier utilizadores = $rate pedidos/s ($(Get-Date -Format 'HH:mm:ss')) --"
        $marker = (Get-Date).ToUniversalTime().ToString('o')
        $profJob = $null
        if ($Profile) {
            $holdSec = [int]($Hold -replace '[^0-9]', ''); if ($Hold.EndsWith('m')) { $holdSec *= 60 }
            $rampSec = [int]($Ramp -replace '[^0-9]', ''); if ($Ramp.EndsWith('m')) { $rampSec *= 60 }
            $profJob = Start-Job -ArgumentList (,$composeFiles), $tierDir, $rampSec, $holdSec -ScriptBlock {
                param($cf, $dir, $ramp, $hold)
                Start-Sleep -Seconds ($ramp + 10)
                $counterDuration = [TimeSpan]::FromSeconds([math]::Max(30, $hold - 30)).ToString('hh\:mm\:ss')
                $cmd = "mkdir -p /out/$dir && (dotnet-counters collect --process-id 1 --refresh-interval 2 --format csv -o /out/$dir/counters --counters System.Runtime,Microsoft.AspNetCore.Hosting --duration $counterDuration >/out/$dir/counters.log 2>&1 &) ; dotnet-trace collect --process-id 1 --profile dotnet-common,dotnet-sampled-thread-time --duration 00:00:40 -o /out/$dir/cpu.nettrace"
                & docker compose @cf exec -T profiler sh -c $cmd 2>&1
            }
        }
        if ($Scenario -eq 'login') {
            $k6Code = K6 @('run', '-e', "LOGINS_PER_MIN=$tier", '-e', "DURATION=$LoginDuration", '-e', "READ_RATE=$BystanderRate", '-e', "ORIGINS=$Origins", '-e', 'SEED_FILE=/out/seed.json',
                '-e', 'BASE_URL=http://127.0.0.1:8080', '-e', "SUMMARY_OUT=/out/$tierDir/summary.json", '/scripts/login-burst.js')
        } else {
        $chaosJob = $null
        if ($Chaos) {
            $chaosJob = Start-Job -ArgumentList (,$composeFiles), (Join-Path $root "$tierDir\chaos-events.csv") -ScriptBlock {
                param($cf, $log)
                $t0 = Get-Date
                function Mark($name) { Add-Content $log ("{0:o},{1},{2}" -f (Get-Date).ToUniversalTime(), [int]((Get-Date) - $t0).TotalSeconds, $name) }
                function Tox { & docker compose @cf exec -T toxiproxy /toxiproxy-cli @args 2>&1 | Out-Null }
                'utc,t_seconds,event' | Set-Content $log
                Start-Sleep -Seconds 60
                Mark 'latencia-200ms-inicio'; Tox toxic add --type latency --attribute latency=200 --toxicName lat sql; Start-Sleep -Seconds 30; Tox toxic delete --toxicName lat sql; Mark 'latencia-200ms-fim'
                Start-Sleep -Seconds 20
                Mark 'latencia-2s-inicio'; Tox toxic add --type latency --attribute latency=2000 --toxicName lat sql; Start-Sleep -Seconds 30; Tox toxic delete --toxicName lat sql; Mark 'latencia-2s-fim'
                Start-Sleep -Seconds 20
                Mark 'corte-inicio'; Tox toggle sql; Mark ('estado-proxy-cortado: ' + ((& docker compose @cf exec -T toxiproxy /toxiproxy-cli inspect sql 2>&1) -join ' ' -replace ',', ';')); Start-Sleep -Seconds 30; Tox toggle sql; Mark ('estado-proxy-reposto: ' + ((& docker compose @cf exec -T toxiproxy /toxiproxy-cli inspect sql 2>&1) -join ' ' -replace ',', ';')); Mark 'corte-fim'
                Start-Sleep -Seconds 40
                # A base vive em tmpfs (um restart apagaria os dados): congela-se o processo 30 s e as ligações abertas são repostas (reset_peer), o que reproduz o que o Web vê num reinício sem perder a semente.
                Mark 'sql-congelado-inicio'; Tox toxic add --type reset_peer --attribute timeout=0 --toxicName rst sql; & docker pause pvload-sqlserver-1 | Out-Null; Start-Sleep -Seconds 30; & docker unpause pvload-sqlserver-1 | Out-Null; Tox toxic delete --toxicName rst sql; Mark 'sql-congelado-fim'
            }
        }
        $k6Code = K6 (@('run', '-e', "USERS=$tier", '-e', "THINK=$ThinkSeconds", '-e', 'SEED_FILE=/out/seed.json', '-e', 'BASE_URL=http://127.0.0.1:8080',
            '-e', "RAMP=$Ramp", '-e', "HOLD=$Hold", '-e', "PRE_VUS=$preVus", '-e', "MAX_VUS=$MaxVus", '-e', "SUMMARY_OUT=/out/$tierDir/summary.json") + $(if ($Chaos) { @('--out', "csv=/out/$tierDir/points.csv") } else { @() }) + @('/scripts/web-scale-load.js'))
        }
        if ($chaosJob) { Receive-Job $chaosJob -Wait -AutoRemoveJob | Out-Host }
        if ($profJob) { Receive-Job $profJob -Wait -AutoRemoveJob | Out-Host }
        Write-Host "k6 terminou com código $k6Code (99 = limiares falhados)"
        if ($Profile) {
            # Consultas mais caras do SQL Server neste patamar (texto parametrizado, sem dados): CPU total, execuções, leituras lógicas.
            $q = "SET NOCOUNT ON; SELECT TOP 15 CAST(qs.total_worker_time/1000 AS bigint) AS cpu_ms, qs.execution_count AS execs, CAST(qs.total_worker_time/NULLIF(qs.execution_count,0) AS bigint) AS cpu_us_per_exec, qs.total_logical_reads AS logical_reads, LEFT(REPLACE(REPLACE(SUBSTRING(st.text,(qs.statement_start_offset/2)+1,120),CHAR(13),' '),CHAR(10),' '),120) AS stmt FROM sys.dm_exec_query_stats qs CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) st WHERE st.dbid IS NULL OR st.dbid=DB_ID() OR 1=1 ORDER BY qs.total_worker_time DESC;"
            $q | & docker compose @composeFiles exec -T sqlserver sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -W -s "|" -i /dev/stdin' 2>&1 | Set-Content (Join-Path $root "$tierDir\sql-top-queries.txt") -Encoding utf8
        }
        $null = K6 @('run', '-e', 'BASE_URL=http://127.0.0.1:8080', '-e', "OUT=/out/$tierDir/verify.json", '/scripts/verify-state.js')
        $state = (& docker inspect pvload-web-1 --format '{{.State.Running}} oom={{.State.OOMKilled}} exit={{.State.ExitCode}}')
        $results += [ordered]@{ users = $tier; targetRps = $rate; k6ExitCode = $k6Code; webState = $state; startedUtc = $marker; finishedUtc = (Get-Date).ToUniversalTime().ToString('o') }
        if ($state -notmatch '^True') { Write-Warning 'O contentor Web deixou de estar em execução; a sequência pára.'; break }
        Start-Sleep -Seconds 20
    }
    & docker compose @composeFiles logs --no-color web 2>&1 | Select-String -Pattern 'fail|crit|OutOfMemory|Unhandled' | Select-Object -Last 30 |
        ForEach-Object { $_.Line -replace 'Password=[^;]+', 'Password=***' } | Set-Content (Join-Path $root 'web-errors.txt') -Encoding utf8
    [ordered]@{ seedSeconds = $seedSeconds; tiers = $results; finishedUtc = (Get-Date).ToUniversalTime().ToString('o') } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $root 'run.json') -Encoding utf8
}
finally {
    if ($sampler) { Stop-Job $sampler -ErrorAction SilentlyContinue; Remove-Job $sampler -Force -ErrorAction SilentlyContinue }
    Remove-Item (Join-Path $root 'seed.json') -ErrorAction SilentlyContinue   # sessões sintéticas: não ficam em disco
    if (-not $KeepStack) { try { & docker compose @composeFiles down -v --remove-orphans 2>&1 | Out-Null } catch { } }
    Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue
}
