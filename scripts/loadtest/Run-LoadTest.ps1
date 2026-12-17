<#
.SYNOPSIS
  Orquestra um teste de carga local e descartável do cofre Web: LocalDB privada, host em loopback, semente, verificador
  de fumo e/ou k6 (por Docker ou binário local), resumo em %TEMP% e limpeza só do que este script criou.

.DESCRIPTION
  1. compila tools/PocketVault.LoadTestHost (a menos que -NoBuild);
  2. prepara uma LocalDB «PocketVaultEmailProof_<guid>» com scripts/testing/Prepare-DisposableLocalDb.ps1;
  3. arranca o host (127.0.0.1, ambiente Testing, perfil APPDATA/LOCALAPPDATA isolado, sem user-secrets);
  4. corre os passos pedidos em -Mode: smoke (Node, sem k6), auth (k6 autenticado), public (k6 público) ou all;
  5. verifica quotas/leases/erros em /__loadtest/verify, guarda tudo em %TEMP%\PocketVaultLoadTest\results-<data>;
  6. pára o host e apaga SÓ a instância LocalDB e as pastas temporárias que esta execução criou.

  Perfil «monsterasp-premium» (SUPOSIÇÃO, ver docs/performance/load-test-2026-11-12.md): o processo do host fica num
  Windows Job Object com limite de memória comprometida de 512 MB (valor publicado pelo MonsterASP.NET) e CPU limitado
  a -Cores núcleos lógicos (por omissão 1; o CPU do plano NÃO é publicado, o valor é uma hipótese de trabalho).
  Um estouro do limite faz falhar alocações/matar o processo; o script regista se o processo morreu ou se o log tem
  OutOfMemory. A base SQL (LocalDB) corre fora do limite.

  Dados exclusivamente sintéticos, nunca produção. Não correr em simultâneo com a suite de testes.

.EXAMPLE
  .\scripts\loadtest\Run-LoadTest.ps1 -Mode smoke
  .\scripts\loadtest\Run-LoadTest.ps1 -Mode all -Profile monsterasp-premium -Cores 1
  .\scripts\loadtest\Run-LoadTest.ps1 -Mode auth -K6Path C:\Tools\k6\k6.exe
#>
[CmdletBinding()]
param(
    [ValidateSet('smoke', 'auth', 'public', 'replica', 'all')][string]$Mode = 'smoke',   # replica = sonda de memória da réplica (fora de «all»)
    [ValidateSet('none', 'monsterasp-premium')][string]$Profile = 'none',
    [ValidateRange(1, 64)][int]$Cores = 1,
    [ValidateRange(64, 8192)][int]$MemoryLimitMB = 512,
    [ValidateRange(0, 65535)][int]$Port = 0,   # 0 = escolhe uma porta livre em loopback
    [ValidateRange(1, 1000)][int]$Vus = 100,
    [string]$Ramp = '30s',
    [string]$Duration = '2m',
    [ValidateRange(1, 1000)][int]$SmokeClients = 20,
    [ValidateRange(0, 2000)][int]$SeedRecords = 10,   # registos «entries» por cofre na semente (o tamanho da tabela muda os planos SQL)
    [ValidateRange(1, 1000)][int]$ReplicaMB = 100,        # tamanho de cada cofre da sonda de memória da réplica (MiB)
    [ValidateRange(1, 20)][int]$ReplicaReaders = 3,
    [string]$K6Path,
    [string]$K6Image = 'grafana/k6',
    [ValidateSet('', 'headers', 'full')][string]$K6HttpDebug = '',   # diagnóstico: K6_HTTP_DEBUG no k6
    [string]$Label = '',
    [switch]$NoBuild,
    [switch]$KeepArtifacts
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$suffix = if ($Label) { "-$Label" } else { '' }
$resultsDir = Join-Path ([IO.Path]::GetTempPath()) "PocketVaultLoadTest\results-$stamp$suffix"
$runDir = Join-Path ([IO.Path]::GetTempPath()) "PocketVaultLoadTest\run-$stamp"
if ($Port -eq 0) {
    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0); $probe.Start(); $Port = $probe.LocalEndpoint.Port; $probe.Stop()
}
$baseUrl = "http://127.0.0.1:$Port"
$samples = New-Object System.Collections.Generic.List[object]
$instance = $null; $runId = $null; $hostProc = $null; $job = $null
$script:exitCode = 1

function Write-Step([string]$text) { Write-Host "[$(Get-Date -Format HH:mm:ss)] $text" -ForegroundColor Cyan }

if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw 'O Node.js é necessário para o verificador de fumo.' }

# --- Job Object (perfil monsterasp-premium) ---------------------------------------------------------------------------
if ($Profile -eq 'monsterasp-premium') {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PvJob {
    [StructLayout(LayoutKind.Sequential)] struct BASIC { public long PerProcessUserTimeLimit; public long PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize; public UIntPtr MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass; public uint SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] struct IOC { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)] struct EXT { public BASIC Basic; public IOC Io; public UIntPtr ProcessMemoryLimit; public UIntPtr JobMemoryLimit; public UIntPtr PeakProcessMemoryUsed; public UIntPtr PeakJobMemoryUsed; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint length);
    [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int cls, IntPtr info, uint length, IntPtr returned);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    const uint JOB_MEMORY = 0x200, KILL_ON_CLOSE = 0x2000;
    public static IntPtr Create(ulong memoryBytes) {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        var info = new EXT(); info.Basic.LimitFlags = JOB_MEMORY | KILL_ON_CLOSE; info.JobMemoryLimit = new UIntPtr(memoryBytes);
        var size = Marshal.SizeOf(typeof(EXT)); var ptr = Marshal.AllocHGlobal(size);
        try { Marshal.StructureToPtr(info, ptr, false); if (!SetInformationJobObject(job, 9, ptr, (uint)size)) throw new System.ComponentModel.Win32Exception(); }
        finally { Marshal.FreeHGlobal(ptr); }
        return job;
    }
    public static void Assign(IntPtr job, IntPtr process) { if (!AssignProcessToJobObject(job, process)) throw new System.ComponentModel.Win32Exception(); }
    public static ulong PeakJobMemory(IntPtr job) {
        var size = Marshal.SizeOf(typeof(EXT)); var ptr = Marshal.AllocHGlobal(size);
        try { if (!QueryInformationJobObject(job, 9, ptr, (uint)size, IntPtr.Zero)) throw new System.ComponentModel.Win32Exception(); return ((EXT)Marshal.PtrToStructure(ptr, typeof(EXT))).PeakJobMemoryUsed.ToUInt64(); }
        finally { Marshal.FreeHGlobal(ptr); }
    }
}
'@
}

function Sample-Host {
    if ($null -eq $hostProc -or $hostProc.HasExited) { return }
    try {
        $hostProc.Refresh()
        $samples.Add([pscustomobject]@{ t = (Get-Date); workingSet = $hostProc.WorkingSet64; privateBytes = $hostProc.PrivateMemorySize64; threads = $hostProc.Threads.Count; cpuSeconds = $hostProc.TotalProcessorTime.TotalSeconds })
    } catch { }
}

function Invoke-Sampled([System.Diagnostics.Process]$process) {
    $null = $process.Handle   # sem isto o ExitCode pode ficar vazio depois de Start-Process -PassThru
    while (-not $process.WaitForExit(1000)) { Sample-Host }
    Sample-Host
}

# --- Captura estruturada de deadlocks (Extended Events) ---------------------------------------------------------------
# Só na LocalDB descartável desta execução. O ring buffer guarda o xml_deadlock_report; no fim exporta o XML bruto (dados
# sintéticos, em %TEMP%) e um resumo sem literais (objeto, índice, modos de lock, vítima, nível de isolamento, primeira
# linha do SQL parametrizado).
function Invoke-LocalDbScalar([string]$instanceName, [string]$sql) {
    $c = New-Object System.Data.SqlClient.SqlConnection "Server=(localdb)\$instanceName;Integrated Security=true;Initial Catalog=master;Encrypt=false;Pooling=false"
    try { $c.Open(); $cmd = $c.CreateCommand(); $cmd.CommandText = $sql; $cmd.CommandTimeout = 60; return $cmd.ExecuteScalar() } finally { $c.Dispose() }
}
function Start-DeadlockCapture([string]$instanceName) {
    [void](Invoke-LocalDbScalar $instanceName "IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = 'pv_deadlock') DROP EVENT SESSION pv_deadlock ON SERVER; CREATE EVENT SESSION pv_deadlock ON SERVER ADD EVENT sqlserver.xml_deadlock_report ADD TARGET package0.ring_buffer (SET max_memory = 16384) WITH (MAX_DISPATCH_LATENCY = 1 SECONDS, STARTUP_STATE = OFF); ALTER EVENT SESSION pv_deadlock ON SERVER STATE = START;")
}
function Export-DeadlockCapture([string]$instanceName, [string]$directory) {
    $xml = Invoke-LocalDbScalar $instanceName "SELECT CAST(t.target_data AS nvarchar(max)) FROM sys.dm_xe_sessions s JOIN sys.dm_xe_session_targets t ON t.event_session_address = s.address WHERE s.name = 'pv_deadlock' AND t.target_name = 'ring_buffer'"
    if ([string]::IsNullOrEmpty($xml)) { return $null }
    [IO.File]::WriteAllText((Join-Path $directory 'deadlock-graphs.xml'), $xml, (New-Object Text.UTF8Encoding($false)))
    $doc = New-Object System.Xml.XmlDocument; $doc.LoadXml($xml)
    $graphs = @()
    foreach ($ev in $doc.SelectNodes('//event[@name="xml_deadlock_report"]')) {
        $dl = $ev.SelectSingleNode('data/value/deadlock'); if ($null -eq $dl) { continue }
        $victims = @($dl.SelectNodes('victim-list/victimProcess') | ForEach-Object { $_.id })
        $procs = @(); foreach ($p in $dl.SelectNodes('process-list/process')) {
            $text = ($p.SelectSingleNode('inputbuf').InnerText -replace '\s+', ' ').Trim(); if ($text.Length -gt 240) { $text = $text.Substring(0, 240) }
            $procs += [ordered]@{ id = $p.id; victim = ($victims -contains $p.id); isolation = $p.isolationlevel; waitresource = $p.waitresource; lockMode = $p.lockMode; transactionName = $p.transactionname; sql = $text }
        }
        $res = @(); foreach ($r in $dl.SelectSingleNode('resource-list').ChildNodes) {
            $res += [ordered]@{ kind = $r.LocalName; object = $r.objectname; index = $r.indexname; mode = $r.mode
                owners = @($r.SelectNodes('owner-list/owner') | ForEach-Object { "$($_.id):$($_.mode)" }); waiters = @($r.SelectNodes('waiter-list/waiter') | ForEach-Object { "$($_.id):$($_.mode)" }) }
        }
        $graphs += [ordered]@{ time = $ev.timestamp; processes = $procs; resources = $res }
    }
    $summary = [ordered]@{ graphCount = $graphs.Count; graphs = $graphs }
    $summary | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $directory 'deadlock-summary.json') -Encoding UTF8
    return $graphs
}

function Read-HostVerify { Invoke-RestMethod -Uri "$baseUrl/__loadtest/verify" -TimeoutSec 60 }

try {
    New-Item -ItemType Directory -Force -Path $resultsDir, $runDir | Out-Null

    if (-not $NoBuild) {
        Write-Step 'A compilar tools/PocketVault.LoadTestHost (Release, -m:1)'
        Push-Location $repo
        try {
            & dotnet build tools/PocketVault.LoadTestHost/PocketVault.LoadTestHost.csproj -c Release -m:1 -p:ClientBuild=false -p:MarketingBuild=false --nologo -v q
            if ($LASTEXITCODE -ne 0) { throw 'A compilação do host falhou.' }
        } finally { Pop-Location }
    }
    $hostExe = Join-Path $repo 'tools\PocketVault.LoadTestHost\bin\Release\net10.0\PocketVault.LoadTestHost.exe'
    if (-not (Test-Path $hostExe)) { throw "Host não encontrado: $hostExe" }

    Write-Step 'A preparar a LocalDB descartável'
    $prepared = & (Join-Path $repo 'scripts\testing\Prepare-DisposableLocalDb.ps1')
    $instance = (($prepared | Where-Object { $_ -like 'POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE=*' }) -split '=', 2)[1]
    $runId = (($prepared | Where-Object { $_ -like 'POCKETVAULT_TEST_SQL_RUN_ID=*' }) -split '=', 2)[1]
    if (-not $instance -or -not $runId -or -not $instance.StartsWith('PocketVaultEmailProof_')) { throw 'Não foi possível ler a instância LocalDB preparada.' }
    Write-Host "  instância $instance"
    $tf = New-Object System.Data.SqlClient.SqlConnection "Server=(localdb)\$instance;Integrated Security=true;Initial Catalog=master;Encrypt=false;Pooling=false"; $tf.Open(); $tfc = $tf.CreateCommand(); $tfc.CommandText = 'DBCC TRACEON(1222,-1) WITH NO_INFOMSGS;'; [void]$tfc.ExecuteNonQuery(); $tf.Dispose()
    $script:xeReady = $false
    try { Start-DeadlockCapture $instance; $script:xeReady = $true; Write-Host '  sessão XE pv_deadlock ativa (xml_deadlock_report, ring_buffer)' }
    catch { Write-Warning "Sessão XE de deadlocks indisponível: $($_.Exception.Message)" }

    # Ambiente do host: variáveis só para o processo filho; perfil isolado; nada herdado de Development/user-secrets.
    $savedEnv = @{}; foreach ($n in 'APPDATA','LOCALAPPDATA','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','DOTNET_PROCESSOR_COUNT','POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE','POCKETVAULT_TEST_SQL_RUN_ID') { $savedEnv[$n] = [Environment]::GetEnvironmentVariable($n) }
    $profileDir = Join-Path $runDir 'profile'
    New-Item -ItemType Directory -Force -Path "$profileDir\Roaming", "$profileDir\Local" | Out-Null
    $env:POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE = $instance
    $env:POCKETVAULT_TEST_SQL_RUN_ID = $runId
    $env:APPDATA = "$profileDir\Roaming"
    $env:LOCALAPPDATA = "$profileDir\Local"
    $env:ASPNETCORE_ENVIRONMENT = 'Testing'
    $env:DOTNET_ENVIRONMENT = 'Testing'
    if ($Profile -eq 'monsterasp-premium') { $env:DOTNET_PROCESSOR_COUNT = "$Cores" } else { Remove-Item Env:\DOTNET_PROCESSOR_COUNT -ErrorAction SilentlyContinue }

    Write-Step "A arrancar o host em $baseUrl (perfil $Profile)"
    $hostOut = Join-Path $resultsDir 'host.out.log'; $hostErr = Join-Path $resultsDir 'host.err.log'
    $hostProc = Start-Process -FilePath $hostExe -ArgumentList '--port', $Port -PassThru -WindowStyle Hidden -RedirectStandardOutput $hostOut -RedirectStandardError $hostErr
    foreach ($n in $savedEnv.Keys) { [Environment]::SetEnvironmentVariable($n, $savedEnv[$n]) }   # o filho já herdou o ambiente isolado
    if ($Profile -eq 'monsterasp-premium') {
        $job = [PvJob]::Create([uint64]$MemoryLimitMB * 1MB)
        [PvJob]::Assign($job, $hostProc.Handle)
        $logical = [Environment]::ProcessorCount
        $take = [Math]::Min($Cores, $logical)
        $mask = [int64]0; for ($i = 0; $i -lt $take; $i++) { $mask = $mask -bor ([int64]1 -shl $i) }
        $hostProc.ProcessorAffinity = [IntPtr]$mask
        Write-Host "  Job Object: memória comprometida <= $MemoryLimitMB MB; afinidade = $take CPU lógico(s) de $logical (máscara 0x$($mask.ToString('X')))"
    }

    $ready = $false
    for ($i = 0; $i -lt 120; $i++) {
        if ($hostProc.HasExited) { throw "O host terminou ao arrancar (código $($hostProc.ExitCode)). Ver $hostOut e $hostErr" }
        try { if ((Invoke-RestMethod "$baseUrl/__loadtest/ping" -TimeoutSec 2).ok) { $ready = $true; break } } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'O host não ficou pronto em 60 s.' }
    Write-Host '  host pronto'
    Sample-Host

    $steps = @()
    if ($Mode -in 'smoke', 'all') { $steps += 'smoke' }
    if ($Mode -in 'auth', 'all') { $steps += 'auth' }
    if ($Mode -in 'public', 'all') { $steps += 'public' }
    if ($Mode -eq 'replica') { $steps += 'replica' }
    $failed = $false

    function Invoke-K6([string]$name, [string]$script, [string[]]$extra) {
        $summary = Join-Path $resultsDir "$name-summary.json"
        $log = Join-Path $resultsDir "$name.k6.log"
        if ($K6Path) {
            if ($K6HttpDebug) { $env:K6_HTTP_DEBUG = $K6HttpDebug }
            $k6Args = @('run', '--quiet', '--summary-trend-stats', 'avg,min,med,p(90),p(95),p(99),max', '-e', "BASE_URL=$baseUrl", '-e', "VUS=$Vus", '-e', "RAMP=$Ramp", '-e', "DURATION=$Duration") + $extra + @('--summary-export', $summary, (Join-Path $PSScriptRoot $script))
            $p = Start-Process -FilePath $K6Path -ArgumentList $k6Args -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
        } else {
            # Docker: o host só escuta em 127.0.0.1; o contentor chega-lhe por host.docker.internal.
            $dockerArgs = @('run', '--rm', '-i', '-v', "$($PSScriptRoot):/scripts:ro", '-v', "$($resultsDir):/out",
                '-e', "BASE_URL=http://host.docker.internal:$Port", '-e', "VUS=$Vus", '-e', "RAMP=$Ramp", '-e', "DURATION=$Duration")
            foreach ($e in $extra) { $dockerArgs += $e.Replace($resultsDir, '/out') }
            if ($K6HttpDebug) { $dockerArgs += @('-e', "K6_HTTP_DEBUG=$K6HttpDebug") }
            $dockerArgs += @($K6Image, 'run', '--quiet', '--summary-trend-stats', 'avg,min,med,p(90),p(95),p(99),max', '--summary-export', "/out/$name-summary.json", "/scripts/$script")
            $p = Start-Process -FilePath docker -ArgumentList $dockerArgs -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
        }
        Invoke-Sampled $p
        Write-Host "  k6 $name terminou com código $($p.ExitCode) (log: $log)"
        if ($p.ExitCode -ne 0) { $script:failed = $true }
        if (Test-Path $summary) {
            $s = Get-Content $summary -Raw | ConvertFrom-Json
            $d = $s.metrics.http_req_duration
            $fmt = { param($v) if ($null -eq $v) { 'n/d' } else { '{0:N1}' -f $v } }
            Write-Host ("  pedidos={0} ({1:N1}/s)  p50={2} ms  p95={3} ms  p99={4} ms  falhados={5:P2}" -f $s.metrics.http_reqs.count, $s.metrics.http_reqs.rate, (& $fmt $d.med), (& $fmt $d.'p(95)'), (& $fmt $d.'p(99)'), $s.metrics.http_req_failed.value)
        }
    }

    foreach ($step in $steps) {
        switch ($step) {
            'smoke' {
                Write-Step "Verificador de fumo (1 + $SmokeClients clientes, sem k6)"
                $out = Join-Path $resultsDir 'smoke.json'
                $log = Join-Path $resultsDir 'smoke.log'
                $p = Start-Process -FilePath node -ArgumentList (Join-Path $PSScriptRoot 'smoke-check.mjs'), '--base', $baseUrl, '--clients', $SmokeClients, '--records', $SeedRecords, '--out', $out -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
                Invoke-Sampled $p
                Get-Content $log | Select-Object -Last 40 | ForEach-Object { Write-Host "  $_" }
                if ($p.ExitCode -ne 0) { $failed = $true; Write-Warning "O verificador de fumo falhou (código $($p.ExitCode))." }
            }
            'auth' {
                Write-Step "k6 autenticado ($Vus VUs; ramp $Ramp; manter $Duration)"
                $seedFile = Join-Path $resultsDir 'seed.json'
                $seedJson = Invoke-RestMethod -Method Post -Uri "$baseUrl/__loadtest/seed?n=$Vus&records=$SeedRecords" -TimeoutSec 600 | ConvertTo-Json -Depth 6 -Compress
                [IO.File]::WriteAllText($seedFile, $seedJson, (New-Object Text.UTF8Encoding($false)))
                $seedArg = if ($K6Path) { "SEED_FILE=$seedFile" } else { "SEED_FILE=/out/seed.json" }
                Invoke-K6 'auth' 'web-authenticated-load.js' @('-e', $seedArg)
                Remove-Item $seedFile -ErrorAction SilentlyContinue   # contém sessões sintéticas; não fica em disco
            }
            'replica' {
                Write-Step "Sonda de memória da réplica ($ReplicaReaders cofres de $ReplicaMB MiB)"
                $out = Join-Path $resultsDir 'replica.json'; $log = Join-Path $resultsDir 'replica.log'
                $p = Start-Process -FilePath node -ArgumentList (Join-Path $PSScriptRoot 'replica-stress.mjs'), '--base', $baseUrl, '--mb', $ReplicaMB, '--readers', $ReplicaReaders, '--out', $out -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
                Invoke-Sampled $p
                Get-Content $log | ForEach-Object { Write-Host "  $_" }
                if ($p.ExitCode -ne 0) { $failed = $true; Write-Warning "A sonda da réplica falhou (código $($p.ExitCode))." }
            }
            'public' {
                Write-Step "k6 público ($Vus VUs)"
                Invoke-K6 'public' 'web-public-load.js' @()
            }
        }
    }

    Write-Step 'Verificação final de quotas, reservas e leases'
    Start-Sleep -Seconds 3
    $hostAlive = -not $hostProc.HasExited
    if ($hostAlive) {
        $verify = Read-HostVerify
        $verify | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $resultsDir 'verify.json') -Encoding UTF8
        $verify | ConvertTo-Json -Depth 5 | Write-Host
        if ($verify.leasesActive -ne 0 -or $verify.reservationsStuck -ne 0 -or $verify.contentsUploading -ne 0) { $failed = $true; Write-Warning 'Há leases, reservas ou uploads por fechar.' }
        if ($verify.storageCounterMatches -ne $true) { $failed = $true; Write-Warning 'O contador global de armazenamento diverge da soma independente.' }
    } else {
        $failed = $true; Write-Warning "O processo do host morreu durante o teste (código $($hostProc.ExitCode))."
    }

    # Memória do processo do host (amostras de 1 s durante os passos) e limite do Job Object.
    $report = [ordered]@{ profile = $Profile; cores = $(if ($Profile -eq 'none') { [Environment]::ProcessorCount } else { $Cores }); memoryLimitMB = $(if ($Profile -eq 'none') { $null } else { $MemoryLimitMB })
        hostSurvived = $hostAlive; hostExitCode = $(if ($hostAlive) { $null } else { $hostProc.ExitCode }); samples = $samples.Count }
    if ($samples.Count -gt 0) {
        $report.peakWorkingSetMB = [math]::Round((($samples | Measure-Object workingSet -Maximum).Maximum) / 1MB, 1)
        $report.peakPrivateBytesMB = [math]::Round((($samples | Measure-Object privateBytes -Maximum).Maximum) / 1MB, 1)
        $report.peakThreads = ($samples | Measure-Object threads -Maximum).Maximum
        $first = $samples[0]; $last = $samples[$samples.Count - 1]
        $span = ($last.t - $first.t).TotalSeconds
        if ($span -gt 0) { $report.avgCpuCores = [math]::Round(($last.cpuSeconds - $first.cpuSeconds) / $span, 2) }
    }
    if ($job) { $report.peakJobCommittedMB = [math]::Round([PvJob]::PeakJobMemory($job) / 1MB, 1) }
    $oom = (Get-Content $hostErr, $hostOut -ErrorAction SilentlyContinue | Select-String -Pattern 'OutOfMemory' -SimpleMatch).Count
    $report.outOfMemoryLogLines = $oom
    if ($oom -gt 0) { $failed = $true }
    $errorLog = Join-Path $env:LOCALAPPDATA "Microsoft\Microsoft SQL Server Local DB\Instances\$instance\error.log"
    if ($script:xeReady) {
        try {
            $graphs = Export-DeadlockCapture $instance $resultsDir
            $report.xeDeadlockGraphs = @($graphs).Count
            Write-Host "  grafos de deadlock XE: $(@($graphs).Count) (deadlock-summary.json)"
            $byShape = @($graphs) | ForEach-Object { ($_.resources | ForEach-Object { "$($_.object)|$($_.index)|$($_.mode)" } | Sort-Object) -join ' ; ' } | Group-Object | Sort-Object Count -Descending
            foreach ($g in $byShape) { Write-Host ("    {0,3}x  {1}" -f $g.Count, $g.Name) }
        } catch { Write-Warning "Exportação XE falhou: $($_.Exception.Message)" }
    }
    $report.sqlDeadlockVictims = if (Test-Path $errorLog) { (Select-String -Path $errorLog -Pattern 'deadlock victim=' -Encoding Unicode | Measure-Object).Count } else { $null }
    $report | ConvertTo-Json | Set-Content (Join-Path $resultsDir 'host-resources.json') -Encoding UTF8
    Write-Step 'Recursos do processo do host'
    $report | ConvertTo-Json | Write-Host

    if ($failed) { Write-Host "RESULTADO: com falhas (ver $resultsDir)" -ForegroundColor Red; $script:exitCode = 1 }
    else { Write-Host "RESULTADO: sem falhas (resultados em $resultsDir)" -ForegroundColor Green; $script:exitCode = 0 }
}
finally {
    Write-Step 'Limpeza (apenas o que esta execução criou)'
    if ($hostProc -and -not $hostProc.HasExited) {
        try { Invoke-WebRequest -Method Post -Uri "$baseUrl/__loadtest/shutdown" -UseBasicParsing -TimeoutSec 5 | Out-Null } catch { }
        if (-not $hostProc.WaitForExit(30000)) { try { $hostProc.Kill() } catch { } }
    }
    if ($job) { }
    if ($instance -and $instance.StartsWith('PocketVaultEmailProof_')) {
        & sqllocaldb stop $instance 2>&1 | Out-Null
        & sqllocaldb delete $instance 2>&1 | Out-Null
        Write-Host "  LocalDB $instance removida"
    }
    if ($runId -and $runId -match '^[0-9a-f]{32}$') {
        $manifest = Join-Path ([IO.Path]::GetTempPath()) "PocketVaultEmailProofRuns\$runId"
        if (Test-Path $manifest) { Remove-Item -Recurse -Force $manifest }
    }
    if (Test-Path $runDir) { Remove-Item -Recurse -Force $runDir -ErrorAction SilentlyContinue }
    if (-not $KeepArtifacts -and (Test-Path (Join-Path $resultsDir 'seed.json'))) { Remove-Item (Join-Path $resultsDir 'seed.json') -ErrorAction SilentlyContinue }
}
exit $script:exitCode
