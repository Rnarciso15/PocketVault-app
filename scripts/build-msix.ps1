# SPDX-License-Identifier: AGPL-3.0-only
<#
.SYNOPSIS
    Gera o pacote MSIX x64 do PocketVault Desktop (sem assinatura comercial: a Microsoft Store assina) a partir de uma publicação.
.DESCRIPTION
    Recusa placeholders e identidades inventadas (usar só os dados do Partner Center, packaging/msix/partner-center-identity.json).
    Nunca toca em dados do utilizador. O cofre num pacote vive em %USERPROFILE%\PocketVault (ADR-0102): o manifesto só declara runFullTrust.
    -ValidateOnly prepara o conteúdo e valida o manifesto XML sem makeappx; não produz pacote.
    -MakeAppxPath indica um makeappx.exe fora do Windows SDK instalado (p. ex. do pacote NuGet Microsoft.Windows.SDK.BuildTools).
    -OutputDirectory predefinido: artifacts/release.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PublishDirectory,
    [Parameter(Mandatory)][string] $IdentityName,
    [Parameter(Mandatory)][string] $Publisher,
    [Parameter(Mandatory)][string] $PublisherDisplayName,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+\.0$')][string] $PackageVersion,
    [string] $AssetsDirectory,
    [string] $MakeAppxPath,
    [string] $OutputDirectory,
    [switch] $ValidateOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $AssetsDirectory) { $AssetsDirectory = Join-Path $root 'packaging/msix/Assets' }
foreach ($value in @($IdentityName, $Publisher, $PublisherDisplayName)) {
    if ($value -match '__|example|placeholder') { throw 'Valor de identidade inválido: usar apenas os dados oficiais do Partner Center.' }
}
if (-not (Test-Path (Join-Path $PublishDirectory 'PocketVault.App.exe'))) { throw 'PocketVault.App.exe não existe na pasta de publicação.' }
foreach ($asset in 'StoreLogo.png', 'Square44x44Logo.png', 'Square150x150Logo.png') {
    if (-not (Test-Path (Join-Path $AssetsDirectory $asset))) { throw "Falta o logótipo $asset (derivado do P azul de branding/)." }
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ("pv-msix-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    Copy-Item -Path (Join-Path $PublishDirectory '*') -Destination $stage -Recurse
    New-Item -ItemType Directory -Path (Join-Path $stage 'Assets') -Force | Out-Null
    Copy-Item -Path (Join-Path $AssetsDirectory '*') -Destination (Join-Path $stage 'Assets') -Recurse -Force
    $manifest = Get-Content (Join-Path $root 'packaging/msix/AppxManifest.template.xml') -Raw
    # R8-B7: os valores do Partner Center entram em atributos XML; escapar impede que um «&» ou aspas parta o manifesto ou acrescente atributos.
    $esc = { param($v) [Security.SecurityElement]::Escape([string]$v) }
    $manifest = $manifest.Replace('__PARTNER_CENTER_IDENTITY_NAME__', (& $esc $IdentityName)).Replace('__PARTNER_CENTER_PUBLISHER__', (& $esc $Publisher)).
        Replace('__PARTNER_CENTER_PUBLISHER_DISPLAY_NAME__', (& $esc $PublisherDisplayName)).Replace('__PACKAGE_VERSION__', (& $esc $PackageVersion))
    if ($manifest -match '__[A-Z_]+__') { throw 'O manifesto ainda tem placeholders.' }
    [xml]$null = $manifest   # falha se o XML for inválido
    Set-Content -LiteralPath (Join-Path $stage 'AppxManifest.xml') -Value $manifest -Encoding utf8
    if ($ValidateOnly) { Write-Host 'Manifesto válido (sem makeappx; nenhum pacote produzido).'; return }
    $makeappx = $MakeAppxPath
    if (-not $makeappx) {
        $makeappx = (Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin" -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
            Where-Object FullName -like '*\x64\*' | Sort-Object FullName -Descending | Select-Object -First 1).FullName
    }
    if (-not $makeappx -or -not (Test-Path $makeappx)) { throw 'makeappx.exe não encontrado: instalar o Windows SDK ou passar -MakeAppxPath.' }
    $out = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'artifacts/release' }
    New-Item -ItemType Directory -Path $out -Force | Out-Null
    $package = Join-Path $out "PocketVault-$PackageVersion-x64.msix"
    & $makeappx pack /d $stage /p $package /o
    if ($LASTEXITCODE -ne 0) { throw 'makeappx falhou.' }
    "$((Get-FileHash $package -Algorithm SHA256).Hash.ToLowerInvariant())  $(Split-Path $package -Leaf)" | Set-Content "$package.sha256"
    Write-Host $package
}
finally { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
