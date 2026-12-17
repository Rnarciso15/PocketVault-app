# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  Soak (Fase H): espera até à hora indicada, corre a carga contínua e amostra memória e CPU dos contentores a cada minuto
  (docker stats) para detetar fugas lentas. Saídas em artifacts\loadtest\<Label>.
#>
[CmdletBinding()]
param([string] $StartAt = '', [string] $Hold = '4h', [int] $Users = 10000, [string] $Label = 'soak4h')
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
if ($StartAt) { $target = [datetime]::Parse($StartAt); while ((Get-Date) -lt $target) { Start-Sleep -Seconds 20 } }
$out = Join-Path $repo "artifacts\loadtest\$Label"; New-Item -ItemType Directory -Force $out | Out-Null
$sampler = Start-Job -ArgumentList (Join-Path $out 'docker-stats.csv') -ScriptBlock {
    param($file)
    'utc,container,mem,cpu' | Set-Content $file
    while ($true) {
        $now = (Get-Date).ToUniversalTime().ToString('o')
        & docker stats --no-stream --format '{{.Name}},{{.MemUsage}},{{.CPUPerc}}' 2>$null | Where-Object { $_ -like 'pvload-*' } | ForEach-Object { "$now,$_" } | Add-Content $file
        Start-Sleep -Seconds 60
    }
}
try { & pwsh -NoProfile -File (Join-Path $here 'Run-ContainerLoadTest.ps1') -Users $Users -Ramp 60s -Hold $Hold -Label $Label *> (Join-Path $repo "artifacts\loadtest\$Label.log") }
finally { Stop-Job $sampler -ErrorAction SilentlyContinue; Remove-Job $sampler -Force -ErrorAction SilentlyContinue }
