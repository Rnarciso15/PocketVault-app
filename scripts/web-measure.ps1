<#
.SYNOPSIS
    Mede /api/vault/replica do PocketVault Web em Development, para decidir a performance com números.

.DESCRIPTION
    Não muda nada no site. Para cada tamanho pedido faz uma réplica sintética (a de desenvolvimento, com as entradas
    repetidas e ids novos; os envelopes são os mesmos, por isso o conteúdo continua cifrado e sem valor), põe-na ao lado
    do host Release e arranca uma instância em http://127.0.0.1:<Port> com o ambiente Development (que serve a réplica
    sem conta, como nos testes). Depois mede, sem Accept-Encoding:
      - o tamanho do corpo;
      - o tamanho depois de gzip (e de Brotli, se o PowerShell 7 estiver disponível), para saber o que a compressão
        renderia, mesmo antes de existir;
      - o tempo até ao primeiro byte e o tempo total, mediana e p95 em N pedidos.
    Cada tamanho usa um processo novo e um pedido de aquecimento que não conta.

    O primeiro pedido de cada instância é aquecimento; o servidor lê e analisa o ficheiro inteiro em cada pedido, e é
    esse o custo que a mediana mostra. Escreve uma tabela em Markdown.

.PARAMETER Entries   Números de entradas da réplica sintética. Por omissão 12, 300 e 3000.
.PARAMETER Runs      Pedidos medidos por tamanho.
.PARAMETER Port      Porta local.
.PARAMETER NoBuild   Não recompila o Release.
.PARAMETER OutFile   Onde guardar a tabela (além de a escrever no ecrã).
#>
[CmdletBinding()]
param(
    [int[]]$Entries = @(12, 300, 3000),
    [int]$Runs = 30,
    [int]$Port = 5290,
    [switch]$NoBuild,
    [string]$OutFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root
[Environment]::CurrentDirectory = $root

if (-not $NoBuild) {
    dotnet build PocketVault.slnx --configuration Release -m:1 --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'O build falhou.' }
}

$hostDir = Join-Path $root 'src\PocketVault.Web\bin\Release\net10.0'
$hostExe = Join-Path $hostDir 'PocketVault.Web.exe'
if (-not (Test-Path $hostExe)) { throw 'Falta o host Release. Corre sem -NoBuild.' }

# A réplica de desenvolvimento é a matéria-prima: 12 entradas e 4 notas, todas cifradas.
$seed = Join-Path $root 'artifacts\web-perf\seed.json'
New-Item -ItemType Directory -Force -Path (Split-Path $seed) | Out-Null
if (-not (Test-Path $seed)) {
    dotnet run --project tools/PocketVault.WebDevelopmentReplica --configuration Release --no-build -- --output $seed | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Não consegui gerar a réplica de desenvolvimento.' }
}

function New-Guid16Base64Url {
    $bytes = [Guid]::NewGuid().ToByteArray()   # o servidor só valida o comprimento e a unicidade
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

# Repetir os mesmos 12 envelopes daria uma compressão de 97 %, que texto cifrado a sério nunca tem. Mantém-se o
# comprimento e os primeiros bytes (o cabeçalho do envelope) e o resto passa a ser aleatório, como o de um cifrado.
$rng = New-Object Security.Cryptography.RNGCryptoServiceProvider
function New-RandomisedEnvelope([string]$Base64Url) {
    $padded = $Base64Url.Replace('-', '+').Replace('_', '/')
    $padded = $padded + ('=' * ((4 - $padded.Length % 4) % 4))
    $bytes = [Convert]::FromBase64String($padded)
    $keep = [math]::Min(24, $bytes.Length)
    $tail = New-Object byte[] ($bytes.Length - $keep)
    $rng.GetBytes($tail)
    [Array]::Copy($tail, 0, $bytes, $keep, $tail.Length)
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function New-ScaledReplica([int]$Count, [string]$Path) {
    $doc = Get-Content -LiteralPath $seed -Raw | ConvertFrom-Json
    $template = @($doc.entries)
    $scaled = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $Count; $i++) {
        $source = $template[$i % $template.Count]
        $scaled.Add([pscustomobject]@{ entryId = New-Guid16Base64Url; envelope = (New-RandomisedEnvelope $source.envelope) })
    }
    $doc.entries = $scaled.ToArray()
    [IO.File]::WriteAllText($Path, ($doc | ConvertTo-Json -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
}

function Get-Percentile([double[]]$Values, [double]$P) {
    $sorted = @($Values | Sort-Object)
    $index = [math]::Min($sorted.Count - 1, [math]::Max(0, [int][math]::Ceiling($P * $sorted.Count) - 1))
    $sorted[$index]
}

$rows = New-Object System.Collections.Generic.List[string]
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromSeconds(60)

foreach ($count in $Entries) {
    $relative = "replica\perf-$count.json"
    $target = Join-Path $hostDir $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    New-ScaledReplica $count $target

    $info = New-Object Diagnostics.ProcessStartInfo $hostExe
    $info.Arguments = "--urls http://127.0.0.1:$Port --VaultReplica:Path=" + ($relative -replace '\\', '/')
    $info.WorkingDirectory = $hostDir
    $info.UseShellExecute = $false
    $info.EnvironmentVariables['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($info)
    try {
        $url = "http://127.0.0.1:$Port/api/vault/replica"
        $up = $false
        foreach ($attempt in 1..60) {
            try { $r = $client.GetAsync($url).Result; if ($r.IsSuccessStatusCode) { $up = $true; break } } catch { }
            Start-Sleep -Milliseconds 500
        }
        if (-not $up) { throw "O host não respondeu para $count entradas." }

        # Cada codificação pedida à mão: o cliente não descomprime, por isso os bytes contados são os que iriam pela rede.
        function Measure-Encoding([string]$Encoding) {
            $ttfb = New-Object System.Collections.Generic.List[double]
            $whole = New-Object System.Collections.Generic.List[double]
            $size = 0
            foreach ($run in 1..($Runs + 1)) {
                $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Get, $url)
                $request.Headers.AcceptEncoding.ParseAdd($Encoding)
                $watch = [Diagnostics.Stopwatch]::StartNew()
                $response = $client.SendAsync($request, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).Result
                $headers = $watch.Elapsed.TotalMilliseconds
                $size = $response.Content.ReadAsByteArrayAsync().Result.Length
                $end = $watch.Elapsed.TotalMilliseconds
                $response.Dispose()
                if ($run -gt 1) { $ttfb.Add($headers); $whole.Add($end) }   # o primeiro é aquecimento
            }
            [pscustomobject]@{ Size = $size; Ttfb = $ttfb.ToArray(); Total = $whole.ToArray() }
        }

        $plain = Measure-Encoding 'identity'
        $gzip = Measure-Encoding 'gzip'
        $brotli = Measure-Encoding 'br'
                $rows.Add(('| {0} | {1:N0} KiB | {2:N0} KiB ({3:P0}) | {4:N0} KiB ({5:P0}) | {6:N1} / {7:N1} | {8:N1} / {9:N1} | {10:N1} / {11:N1} |' -f
            $count, ($plain.Size / 1KB), ($gzip.Size / 1KB), ($gzip.Size / $plain.Size), ($brotli.Size / 1KB), ($brotli.Size / $plain.Size),
            (Get-Percentile $plain.Ttfb 0.5), (Get-Percentile $plain.Ttfb 0.95),
            (Get-Percentile $plain.Total 0.5), (Get-Percentile $plain.Total 0.95),
            (Get-Percentile $gzip.Total 0.5), (Get-Percentile $brotli.Total 0.5)))
    }
    finally {
        if ($process -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit(5000) | Out-Null }
        Remove-Item -LiteralPath $target -ErrorAction SilentlyContinue
    }
}

$table = @(
    '| Entradas | Corpo | gzip (pedido) | Brotli (pedido) | 1.º byte ms sem compressão (mediana / p95) | Total ms sem compressão (mediana / p95) | Total ms gzip / Brotli (mediana) |',
    '|---:|---:|---:|---:|---:|---:|---:|'
) + $rows
$table | ForEach-Object { Write-Host $_ }
if ($OutFile) { $table | Set-Content -LiteralPath $OutFile -Encoding UTF8 }
