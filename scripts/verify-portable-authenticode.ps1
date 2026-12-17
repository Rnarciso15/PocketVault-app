[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Path,

    [Parameter(Mandatory = $false)]
    [string]$ExpectedSignerThumbprint,

    [Parameter(Mandatory = $false)]
    [switch]$AllowUnsigned
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Path).Path
$extensions = @('.exe', '.dll', '.sys', '.ocx', '.cpl', '.scr')
if ((Get-Item -LiteralPath $root).PSIsContainer) {
    $binaries = @(Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object { $extensions -contains $_.Extension.ToLowerInvariant() })
} else {
    $binaries = @((Get-Item -LiteralPath $root))
    if ($extensions -notcontains [IO.Path]::GetExtension($root).ToLowerInvariant()) {
        throw 'O caminho não aponta para um binário PE suportado.'
    }
}
if ($binaries.Count -eq 0) { throw 'A pasta publicada não contém binários PE para validar.' }

$expected = $null
if (-not [string]::IsNullOrWhiteSpace($ExpectedSignerThumbprint)) {
    $expected = ($ExpectedSignerThumbprint -replace '\s', '').ToUpperInvariant()
    if ($expected -notmatch '^[0-9A-F]{40}$') {
        throw 'A impressão digital esperada do publicador tem um formato inválido.'
    }
}

$productBinaries = 0
$unsignedProductBinaries = 0
$signedProductBinaries = 0
foreach ($binary in $binaries) {
    $result = Get-AuthenticodeSignature -LiteralPath $binary.FullName
    $isProductBinary = $binary.BaseName -match '^PocketVault(?:[._-]|$)'
    if ($isProductBinary) { $productBinaries++ }
    if ($result.Status -eq [Management.Automation.SignatureStatus]::NotSigned) {
        if ($isProductBinary) { $unsignedProductBinaries++ }
        continue
    }
    if ($result.Status -ne [Management.Automation.SignatureStatus]::Valid) {
        throw "Assinatura Authenticode inválida em '$($binary.Name)' (estado: $($result.Status))."
    }
    if ($null -eq $result.SignerCertificate) {
        throw "A assinatura Authenticode de '$($binary.Name)' não identifica um publicador."
    }
    if ($isProductBinary -and $null -eq $expected) {
        throw 'Foi encontrada uma assinatura, mas não está configurada a impressão digital do publicador esperado.'
    }
    $actual = ($result.SignerCertificate.Thumbprint -replace '\s', '').ToUpperInvariant()
    if ($isProductBinary -and $actual -ne $expected) {
        throw "A assinatura Authenticode de '$($binary.Name)' pertence a um publicador inesperado."
    }
    if ($isProductBinary) { $signedProductBinaries++ }
}

if ($productBinaries -eq 0) { throw 'A publicação não contém binários PocketVault para validar.' }
if ($signedProductBinaries -gt 0 -and $unsignedProductBinaries -gt 0) {
    throw 'A publicação tem assinatura parcial nos binários PocketVault.'
}
if ($expected -and $unsignedProductBinaries -gt 0) {
    throw "A publicação configurou um publicador, mas $unsignedProductBinaries binários PocketVault não estão assinados."
}
if ($unsignedProductBinaries -gt 0 -and -not $AllowUnsigned) {
    throw "A publicação PocketVault não está assinada Authenticode ($unsignedProductBinaries binários unsigned)."
}

$mode = if ($signedProductBinaries -eq $productBinaries) { 'signed' } else { 'unsigned' }
Write-Host "Authenticode PocketVault: $mode; binários de produto: $productBinaries; assinados: $signedProductBinaries; sem assinatura: $unsignedProductBinaries; binários de dependências verificados: $($binaries.Count - $productBinaries)."
[pscustomobject]@{ Mode = $mode; ProductBinaryCount = $productBinaries; SignedCount = $signedProductBinaries; UnsignedCount = $unsignedProductBinaries }
