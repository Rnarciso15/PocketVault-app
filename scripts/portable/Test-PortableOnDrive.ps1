<#
.SYNOPSIS
    Teste sintético do PocketVault Portable numa unidade descartável (ADR-0104). Só escreve na pasta de teste indicada.
.DESCRIPTION
    Extrai o ZIP numa pasta NOVA da unidade, cria um cofre sintético com a sonda (tools/PocketVault.PortableProbe), mede desbloqueio e commits,
    mata o processo a meio de escritas N vezes, verifica integridade e escritas confirmadas, e arranca a app para ver a política do
    sistema de ficheiros. NUNCA usar numa unidade com dados reais. No fim apaga a pasta de teste (use -Keep para a manter).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z]$')][string]$DriveLetter,
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][string]$ProbeExe,
    [int]$KillCycles = 10,
    [switch]$Keep
)
Set-StrictMode -Version Latest; $ErrorActionPreference = 'Stop'
$vol = Get-Volume -DriveLetter $DriveLetter
"Unidade {0}: {1}, {2}, {3:N1} GB" -f $DriveLetter, $vol.FileSystem, $vol.DriveType, ($vol.Size/1GB)
if ($vol.DriveType -ne 'Removable') { throw 'Só unidades removíveis.' }
$test = "${DriveLetter}:\PV-PORTABLE-TESTE"
if (Test-Path -LiteralPath $test) { throw 'A pasta de teste já existe; apaga-a primeiro.' }
New-Item -ItemType Directory $test | Out-Null
try {
    $sw = [Diagnostics.Stopwatch]::StartNew(); Expand-Archive -LiteralPath $Zip -DestinationPath $test; "extrair: {0:N1} s" -f $sw.Elapsed.TotalSeconds
    $app = "$test\PocketVault-Portable"; $db = "$app\PocketVaultData\data\vault.db"
    $p = Start-Process "$app\PocketVault.App.exe" -PassThru -WorkingDirectory $app; Start-Sleep 9
    "janela principal após 9 s (vazio = diálogo de recusa): '$($p.MainWindowTitle)'"; $p | Stop-Process -Force
    if (-not (Test-Path "$app\PocketVaultData")) { "A app recusou o sistema de ficheiros ($($vol.FileSystem)); testes de cofre feitos só com a sonda." }
    & $ProbeExe create $db
    & $ProbeExe verify $db
    $ack = "$test\ack.txt"; $prev = 20; $ok = 0
    for ($n = 1; $n -le $KillCycles; $n++) {
        Remove-Item $ack -ErrorAction SilentlyContinue
        $w = Start-Process $ProbeExe -ArgumentList 'writer', $db, $ack -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds (4500 + (Get-Random -Max 3000)); $w | Stop-Process -Force; $w.WaitForExit()
        $acked = if ((Test-Path $ack) -and (Get-Content $ack)) { [int](Get-Content $ack) - 999 } else { 0 }
        $v = & $ProbeExe verify $db; $cnt = [int]([regex]::Match($v, 'entries=(\d+)').Groups[1].Value)
        if (($v -match 'integrity=ok') -and (($cnt - $prev) -ge $acked)) { $ok++ } else { "CICLO $n PROBLEMA: $v (acked=$acked)" }
        $prev = $cnt
    }
    "mortes de processo: $ok/$KillCycles sem perda confirmada"
} finally {
    if (-not $Keep -and (Test-Path -LiteralPath $test)) { Remove-Item -LiteralPath $test -Recurse -Force }
}
