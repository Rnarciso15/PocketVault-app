<#
.SYNOPSIS
    Atualiza manualmente uma pasta do PocketVault Portable preservando PocketVaultData (ADR-0104).
.DESCRIPTION
    Verifica o SHA-256 do ZIP novo contra o ficheiro .sha256, recusa se o PocketVault estiver aberto ou se a pasta de destino
    não tiver o marcador, extrai para uma pasta temporária junto do destino, e só então substitui os ficheiros do programa.
    Nunca apaga nem sobrescreve PocketVaultData.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][string]$Target
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$zipFull = (Resolve-Path -LiteralPath $Zip).Path
$targetFull = (Resolve-Path -LiteralPath $Target).Path.TrimEnd('\')
$expected = ((Get-Content -LiteralPath "$zipFull.sha256" -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
$actual = (Get-FileHash -LiteralPath $zipFull -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) { throw 'SHA-256 não coincide: atualização recusada, nada foi alterado.' }
if (-not (Test-Path -LiteralPath (Join-Path $targetFull 'pocketvault.portable'))) { throw 'O destino não é uma pasta PocketVault Portable (falta o marcador).' }
if (Get-Process PocketVault.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ([WildcardPattern]::Escape($targetFull) + '\*') }) { throw 'Fecha o PocketVault antes de atualizar.' }
$tmp = Join-Path $targetFull ('.update-' + [guid]::NewGuid().ToString('N'))
try {
    Expand-Archive -LiteralPath $zipFull -DestinationPath $tmp
    # Nenhuma entrada do ZIP pode ter saído da pasta temporária (entradas com «..»).
    $tmpRoot = [IO.Path]::GetFullPath($tmp).TrimEnd('\') + '\'
    foreach ($entry in Get-ChildItem -LiteralPath $tmp -Recurse -Force) {
        if (-not ([IO.Path]::GetFullPath($entry.FullName) + '\').StartsWith($tmpRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'ZIP com entradas fora da pasta temporária: atualização recusada.' }
    }
    $src = Join-Path $tmp 'PocketVault-Portable'
    if (-not (Test-Path -LiteralPath (Join-Path $src 'PocketVault.App.exe'))) { throw 'ZIP inesperado.' }
    if (Test-Path -LiteralPath (Join-Path $src 'PocketVaultData')) { throw 'O ZIP não deve conter PocketVaultData.' }
    # Troca com retrocesso (R8-M3): a versão atual vai para uma pasta .old e só é apagada depois de a nova estar copiada; se a cópia
    # falhar a meio, repõe-se a versão anterior (com o marcador) em vez de deixar a pasta sem programa.
    $old = Join-Path $targetFull ('.old-' + [guid]::NewGuid().ToString('N'))
    $keep = @('PocketVaultData', (Split-Path $tmp -Leaf), (Split-Path $old -Leaf))
    New-Item -ItemType Directory -Path $old | Out-Null
    $moved = @()
    try {
        foreach ($item in Get-ChildItem -LiteralPath $targetFull -Force | Where-Object { $_.Name -notin $keep }) {
            Move-Item -LiteralPath $item.FullName -Destination $old
            $moved += $item.Name
        }
        Copy-Item -Path (Join-Path $src '*') -Destination $targetFull -Recurse -Force
        if (-not (Test-Path -LiteralPath (Join-Path $targetFull 'pocketvault.portable'))) { throw 'A nova versão não traz o marcador pocketvault.portable.' }
    } catch {
        $failure = $_
        foreach ($item in Get-ChildItem -LiteralPath $targetFull -Force | Where-Object { $_.Name -notin $keep }) { Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction SilentlyContinue }
        foreach ($name in $moved) { Move-Item -LiteralPath (Join-Path $old $name) -Destination $targetFull -Force }
        Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue
        throw "Atualização falhou e a versão anterior foi reposta: $($failure.Exception.Message)"
    }
    Remove-Item -LiteralPath $old -Recurse -Force
} finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}
Write-Host 'Atualizado. PocketVaultData preservada.'
