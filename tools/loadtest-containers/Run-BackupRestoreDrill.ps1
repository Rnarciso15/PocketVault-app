# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  Fase K: ensaio de backup e restauro REAIS (BACKUP/RESTORE VERIFYONLY/RESTORE) numa base descartável semeada com dados sintéticos,
  dentro do contentor SQL (o .bak vive no contentor), com comparação por tabela (linhas e CHECKSUM_AGG) entre origem e cópia restaurada.
#>
[CmdletBinding()]
param([string] $Label = "drill-$(Get-Date -Format 'yyyyMMdd-HHmmss')", [int] $Accounts = 300, [int] $Records = 20)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$root = Join-Path $repo "artifacts\security\backup-drill\$Label"
New-Item -ItemType Directory -Force $root | Out-Null
$composeFiles = @('-f', (Join-Path $here 'docker-compose.loadtest.yml'))
$bytes = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$pwd = 'Pv' + ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '') + 'x9!Q'
$env:MSSQL_SA_PASSWORD = $pwd; $env:LOADTEST_OUT = $root
$env:SQL_CPUS = '4'; $env:SQL_MEM = '4g'; $env:SQL_MEMORY_MB = '3072'; $env:WEB_CPUS = '2'; $env:WEB_MEM = '1g'; $env:WEB_SQL_POOL = '100'
$env:K6_CPUS = '2'; $env:K6_MEM = '2g'; $env:RL_GLOBAL = '10000000'; $env:RL_GLOBAL_WRITES = '10000000'; $env:RL_GLOBAL_READS = '10000000'; $env:LOADTEST_POOL_BLOCKING = 'default'
function Dc { & docker compose @composeFiles @args | Out-Host; if ($LASTEXITCODE -ne 0) { throw "docker compose $($args -join ' ') falhou" } }
function Sql([string] $query, [string] $db = 'master') {
    $out = & docker compose @composeFiles exec -T -e SQLCMDPASSWORD=$pwd sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -d $db -h -1 -s '|' -b -Q "SET NOCOUNT ON; $query" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd falhou: $out" }
    $out
}
try {
    try { & docker compose @composeFiles down -v --remove-orphans 2>&1 | Out-Null } catch { }
    Dc build web; Dc up -d --wait sqlserver; Dc up -d --no-deps web
    for ($i = 0; $i -lt 90; $i++) { Start-Sleep -Seconds 2; if (((& docker compose @composeFiles logs web 2>&1) -join "`n") -match 'READY http') { break } }
    & docker compose @composeFiles --profile k6 run --rm --no-deps k6 run --quiet --no-color -e TOTAL=$Accounts -e RECORDS=$Records -e LOGIN=1 -e BASE_URL=http://127.0.0.1:8080 /scripts/seed-batch.js | Out-Host
    $db = (Sql "SELECT TOP 1 name FROM sys.databases WHERE name LIKE 'PocketVaultTest_%'").Trim()
    $restored = "${db}_restored"
    $tables = (Sql "SELECT s.name+'.'+t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id ORDER BY 1" $db) | Where-Object { $_ -and $_.Trim() }
    $fingerprint = {
        param($database)
        $rows = foreach ($t in $tables) {
            $t = $t.Trim()
            try { $r = (Sql "SELECT CAST(COUNT_BIG(*) AS varchar(30))+'|'+CAST(ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)),0) AS varchar(30)) FROM $t" $database).Trim() }
            catch { $r = (Sql "SELECT CAST(COUNT_BIG(*) AS varchar(30))+'|sem-checksum' FROM $t" $database).Trim() }   # tipos que o BINARY_CHECKSUM não aceita: só contagem
            "$t|$r"
        }
        $rows
    }
    $before = & $fingerprint $db
    $start = Get-Date
    Sql "BACKUP DATABASE [$db] TO DISK = N'/var/opt/mssql/drill.bak' WITH FORMAT, INIT, CHECKSUM" | Out-Null
    $tBackup = (Get-Date) - $start
    Sql "RESTORE VERIFYONLY FROM DISK = N'/var/opt/mssql/drill.bak' WITH CHECKSUM" | Out-Null
    $files = Sql "RESTORE FILELISTONLY FROM DISK = N'/var/opt/mssql/drill.bak'"
    $logical = $files | ForEach-Object { ($_ -split '\|')[0..2] } | Out-Null
    $moves = @(); $n = 0
    foreach ($line in $files) { $p = ($line -split '\|') | ForEach-Object { $_.Trim() }; if ($p.Count -ge 3) { $ext = if ($p[2] -eq 'L') { 'ldf' } else { 'mdf' }; $moves += "MOVE N'$($p[0])' TO N'/var/opt/mssql/data/${restored}_$n.$ext'"; $n++ } }
    $start = Get-Date
    Sql "RESTORE DATABASE [$restored] FROM DISK = N'/var/opt/mssql/drill.bak' WITH CHECKSUM, $($moves -join ', ')" | Out-Null
    $tRestore = (Get-Date) - $start
    $after = & $fingerprint $restored
    $diff = Compare-Object $before $after
    $result = [pscustomobject]@{ database = $db; tables = $tables.Count; backupSeconds = [math]::Round($tBackup.TotalSeconds, 1); restoreSeconds = [math]::Round($tRestore.TotalSeconds, 1)
        totalRows = ($before | ForEach-Object { [long](($_ -split '\|')[1]) } | Measure-Object -Sum).Sum; differences = @($diff).Count; integrity = (Sql "DBCC CHECKDB ([$restored]) WITH NO_INFOMSGS; SELECT 'ok'" | Select-Object -Last 1) }
    $result | ConvertTo-Json | Set-Content (Join-Path $root 'result.json') -Encoding utf8
    $before | Set-Content (Join-Path $root 'before.txt'); $after | Set-Content (Join-Path $root 'after.txt')
    $result | Format-List | Out-Host
} finally {
    Remove-Item (Join-Path $root 'seed.json') -ErrorAction SilentlyContinue
    try { & docker compose @composeFiles --profile k6 down -v --remove-orphans 2>&1 | Out-Null } catch { }
}
