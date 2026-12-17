<#
.SYNOPSIS
    Constrói o ZIP experimental do PocketVault Portable (ADR-0104) e o respetivo SHA-256. Não publica nem assina.
.DESCRIPTION
    Publica o canal Portable (-p:PocketVaultPortable=true, self-contained win-x64, pasta, sem single-file nem trimming), junta o marcador
    pocketvault.portable e o LEIA-ME de verificação, cria o ZIP e escreve <zip>.sha256. A saída tem de ficar fora do repositório.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')][string]$Version = '0.0.0-portable.experimental'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path.TrimEnd('\')
$target = [IO.Path]::GetFullPath($OutputPath).TrimEnd('\')
if ($target.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or $target -eq $root) { throw 'A saída tem de ficar fora do repositório.' }
if (Test-Path -LiteralPath $target) { throw 'O destino já existe; escolhe uma pasta nova.' }
$stage = Join-Path $target 'PocketVault-Portable'
New-Item -ItemType Directory -Path $stage | Out-Null
dotnet publish (Join-Path $root 'src/PocketVault.App/PocketVault.App.csproj') -c Release -r win-x64 --self-contained true -m:1 `
    -p:PocketVaultPortable=true -p:Version=$Version -o $stage
if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }
Set-Content -LiteralPath (Join-Path $stage 'pocketvault.portable') -Value 'PocketVault Portable marker v1' -Encoding ascii
Copy-Item (Join-Path $PSScriptRoot 'LEIA-ME-PORTABLE.txt') (Join-Path $stage 'LEIA-ME.txt')
Copy-Item (Join-Path $PSScriptRoot 'Update-PocketVaultPortable.ps1') $stage
$zip = Join-Path $target "PocketVault-Portable-$Version-win-x64.zip"
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Value "$hash *$(Split-Path $zip -Leaf)" -Encoding ascii
Write-Host "ZIP: $zip"; Write-Host "SHA-256: $hash"
