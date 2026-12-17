<#
.SYNOPSIS
    Publica o Desktop self-contained e constrói um MSI por utilizador.
.DESCRIPTION
    Gera um pré-lançamento local sem instalar, iniciar a aplicação ou alterar cofres.
    Usa uma pasta nova; o MSI gere apenas os binários e atalhos, nunca AppData\PocketVault.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')]
    [string]$Version = '0.5.0-alpha.1',
    [string]$AuthenticodeCertificateThumbprint,
    [string]$AuthenticodeTimestampServer
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Construir o MSI requer Windows.' }
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$target = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $target) { throw 'O destino já existe. Escolher uma pasta nova para o setup.' }
$versionPrefix = $Version.Split('-', 2)[0]
$thumbprintProvided = -not [string]::IsNullOrWhiteSpace($AuthenticodeCertificateThumbprint)
$timestampProvided = -not [string]::IsNullOrWhiteSpace($AuthenticodeTimestampServer)
if ($thumbprintProvided -ne $timestampProvided) { throw 'A assinatura Authenticode requer certificado e servidor de carimbo temporal em conjunto.' }
$signingArguments = @()
if ($thumbprintProvided) {
    $thumbprint = ($AuthenticodeCertificateThumbprint -replace '\s', '').ToUpperInvariant()
    if ($thumbprint -notmatch '^[0-9A-F]{40}$') { throw 'A impressão digital Authenticode tem um formato inválido.' }
    [Uri]$timestampUri = $null
    if (-not [Uri]::TryCreate($AuthenticodeTimestampServer, [UriKind]::Absolute, [ref]$timestampUri) -or $timestampUri.Scheme -ne 'https') { throw 'O servidor de carimbo temporal Authenticode tem de usar HTTPS.' }
    $certificates = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { (($_.Thumbprint -replace '\s', '').ToUpperInvariant()) -eq $thumbprint })
    if ($certificates.Count -ne 1 -or -not $certificates[0].HasPrivateKey) { throw 'O certificado Authenticode não existe no armazenamento do utilizador atual ou não tem chave privada.' }
    $certificate = $certificates[0]
    $signingArguments = @('-AuthenticodeCertificateThumbprint', $thumbprint, '-AuthenticodeTimestampServer', $timestampUri.AbsoluteUri)
}
$numbers = @($versionPrefix.Split('.') | ForEach-Object { [int]$_ })
if ($numbers[0] -gt 255 -or $numbers[1] -gt 255 -or $numbers[2] -gt 65535) {
    throw 'A versão excede os limites MAJOR.MINOR.PATCH do Windows Installer.'
}
$payload = Join-Path $target 'payload'
$package = Join-Path $target 'setup'
New-Item -ItemType Directory -Path $target | Out-Null
& (Join-Path $PSScriptRoot 'publish-portable.ps1') -OutputPath $payload -Version $Version @signingArguments
$verificationArguments = @{ Path = $payload; AllowUnsigned = $true }
if ($thumbprintProvided) { $verificationArguments.ExpectedSignerThumbprint = $thumbprint }
$verification = & (Join-Path $PSScriptRoot 'verify-portable-authenticode.ps1') @verificationArguments
if ($thumbprintProvided -and $verification.Mode -ne 'signed') { throw 'A build com certificado configurado tem de assinar todos os binários do produto.' }
if (-not (Test-Path -LiteralPath (Join-Path $payload 'PocketVault.manifest.json'))) {
    throw 'A publicação não produziu o manifesto.'
}
$publishedFiles = Join-Path $target 'PublishedFiles.wxs'
& (Join-Path $PSScriptRoot 'write-desktop-msi-files.ps1') -PayloadPath $payload -OutputFile $publishedFiles
# Rebuild evita reutilizar a saída MSI de outra publicação com o mesmo nome/versão.
dotnet build (Join-Path $projectRoot 'installer/PocketVault.Setup.wixproj') --configuration Release -m:1 -t:Rebuild "/p:PayloadDirectory=$payload" "/p:PublishedFilesSource=$publishedFiles" "/p:PackageVersion=$versionPrefix" "/p:OutputPath=$package/"
if ($LASTEXITCODE -ne 0) { throw 'A construção do MSI falhou.' }
$msi = Join-Path $package "PocketVault-Setup-$versionPrefix-win-x64.msi"
if (-not (Test-Path -LiteralPath $msi -PathType Leaf)) { throw 'Não foi produzido um MSI.' }
if ($thumbprintProvided) {
    $signature = Set-AuthenticodeSignature -LiteralPath $msi -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $timestampUri.AbsoluteUri
    if ($signature.Status -ne [Management.Automation.SignatureStatus]::Valid -or $null -eq $signature.TimeStamperCertificate -or (($signature.SignerCertificate.Thumbprint -replace '\s', '').ToUpperInvariant()) -ne $thumbprint) {
        throw 'Não foi possível assinar e validar o MSI com o publicador configurado.'
    }
}
$hash = (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$msi.sha256", "$hash  $([IO.Path]::GetFileName($msi))`n", [Text.UTF8Encoding]::new($false))
$record = [ordered]@{
    product = 'PocketVault'; version = $Version; msiVersion = $versionPrefix
    runtime = 'win-x64'; selfContained = $true; scope = 'perUser'
    authenticode = $(if ($thumbprintProvided) { 'signed' } else { 'unsigned' }); signerThumbprint = $(if ($thumbprintProvided) { $thumbprint } else { $null }); releaseApproved = $false
    sourceCommit = (git -C $projectRoot rev-parse HEAD | Out-String).Trim()
    sourceDirty = -not [string]::IsNullOrWhiteSpace((git -C $projectRoot status --porcelain | Out-String))
    generatedUtc = [DateTime]::UtcNow.ToString('O'); sha256 = $hash
}
[IO.File]::WriteAllText((Join-Path $package 'setup-build.json'), ($record | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
Write-Host "MSI de pré-lançamento: $msi"
