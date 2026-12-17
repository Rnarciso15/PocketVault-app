[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,
    # Opcional. Omitido, a publicação mantém a versão por omissão do SDK, por isso a
    # invocação documentada com apenas -OutputPath fica inalterada. O workflow de
    # release passa a tag sem o "v" inicial, por exemplo 0.3.0-alpha.
    [Parameter(Mandatory = $false)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')]
    [string]$Version,

    [Parameter(Mandatory = $false)]
    [string]$AuthenticodeCertificateThumbprint,

    [Parameter(Mandatory = $false)]
    [string]$AuthenticodeTimestampServer
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$target = [IO.Path]::GetFullPath($OutputPath)
$runtimeDirectories = @('data', 'backups', 'config', 'logs', 'tmp') | ForEach-Object { [IO.Path]::GetFullPath((Join-Path $projectRoot $_)) }
if ($target -eq $projectRoot -or $runtimeDirectories -contains $target) {
    throw 'A publicação tem de usar uma pasta separada; nunca use a raiz da aplicação ou um diretório de runtime.'
}
if (Test-Path -LiteralPath $target) {
    throw 'O destino de publicação já existe. Escolha uma nova pasta vazia; o script não substitui ficheiros existentes.'
}

$thumbprintProvided = -not [string]::IsNullOrWhiteSpace($AuthenticodeCertificateThumbprint)
$timestampProvided = -not [string]::IsNullOrWhiteSpace($AuthenticodeTimestampServer)
if ($thumbprintProvided -ne $timestampProvided) {
    throw 'A assinatura Authenticode requer em conjunto o certificado e o servidor de carimbo temporal.'
}
$certificate = $null
$timestampUri = $null
$thumbprint = $null
if ($thumbprintProvided) {
    if (-not [Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([Runtime.InteropServices.OSPlatform]::Windows)) {
        throw 'A assinatura Authenticode requer um runner Windows controlado.'
    }
    $thumbprint = ($AuthenticodeCertificateThumbprint -replace '\s', '').ToUpperInvariant()
    if ($thumbprint -notmatch '^[0-9A-F]{40}$') { throw 'A impressão digital do certificado Authenticode tem um formato inválido.' }
    [Uri]$timestampUri = $null
    if (-not [Uri]::TryCreate($AuthenticodeTimestampServer, [UriKind]::Absolute, [ref]$timestampUri) -or $timestampUri.Scheme -ne 'https') {
        throw 'O servidor de carimbo temporal Authenticode tem de usar HTTPS.'
    }
    $certificates = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { (($_.Thumbprint -replace '\s', '').ToUpperInvariant()) -eq $thumbprint })
    if ($certificates.Count -ne 1) { throw 'O certificado Authenticode configurado não existe no armazenamento do utilizador atual.' }
    $certificate = $certificates[0]
    if (-not $certificate.HasPrivateKey -or $certificate.NotBefore.ToUniversalTime() -gt [DateTime]::UtcNow -or $certificate.NotAfter.ToUniversalTime() -le [DateTime]::UtcNow) {
        throw 'O certificado Authenticode não tem chave privada utilizável ou não está dentro da validade.'
    }
    $codeSigningOid = '1.3.6.1.5.5.7.3.3'
    if (-not ($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId.Value -eq $codeSigningOid })) {
        throw 'O certificado Authenticode não permite assinatura de código.'
    }
}

# O MSBuild só aceita AssemblyVersion e FileVersion numéricos, por isso uma tag de
# pré-lançamento é dividida: 0.3.0-alpha publica assemblies marcados 0.3.0.0 cuja versão
# informativa continua a ler-se 0.3.0-alpha. Um array vazio faz splat de nada, por isso
# omitir -Version deixa o comando de publicação idêntico ao documentado no README.
$versionArguments = @()
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $versionParts = $Version.Split('-', 2)
    $versionPrefix = $versionParts[0]
    $versionSuffix = if ($versionParts.Length -eq 2) { $versionParts[1] } else { '' }
    $versionArguments = @(
        "/p:VersionPrefix=$versionPrefix",
        "/p:VersionSuffix=$versionSuffix",
        "/p:AssemblyVersion=$versionPrefix.0",
        "/p:FileVersion=$versionPrefix.0",
        "/p:InformationalVersion=$Version"
    )
}

New-Item -ItemType Directory -Path $target | Out-Null
try {
    dotnet publish (Join-Path $projectRoot 'src\PocketVault.App\PocketVault.App.csproj') --configuration Release --runtime win-x64 --self-contained true --output $target -m:1 /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:PublishTrimmed=false /p:PublishReadyToRun=false /p:DebugType=None /p:DebugSymbols=false @versionArguments
    if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }

    if ($thumbprintProvided) {
        $productBinaries = @(Get-ChildItem -LiteralPath $target -File -Recurse | Where-Object { $_.BaseName -match '^PocketVault(?:[._-]|$)' -and @('.exe', '.dll') -contains $_.Extension.ToLowerInvariant() })
        if ($productBinaries.Count -eq 0) { throw 'A publicação não contém binários PocketVault para assinar.' }
        foreach ($binary in $productBinaries) {
            $signature = Set-AuthenticodeSignature -LiteralPath $binary.FullName -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $timestampUri.AbsoluteUri
            if ($signature.Status -ne [Management.Automation.SignatureStatus]::Valid -or $null -eq $signature.SignerCertificate -or $null -eq $signature.TimeStamperCertificate -or (($signature.SignerCertificate.Thumbprint -replace '\s', '').ToUpperInvariant()) -ne $thumbprint) {
                throw "Não foi possível assinar e validar '$($binary.Name)' com o publicador configurado."
            }
        }
    }

    $files = Get-ChildItem -LiteralPath $target -File -Recurse | Sort-Object FullName
    $manifest = [ordered]@{
        product = 'PocketVault'
        runtime = 'win-x64'
        selfContained = $true
        generatedUtc = [DateTime]::UtcNow.ToString('O')
        files = @($files | ForEach-Object { [ordered]@{ path = $_.FullName.Substring($target.Length).TrimStart('\', '/'); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } })
    }
    # Written with UTF8Encoding($false) rather than -Encoding utf8NoBOM: that switch only
    # exists in PowerShell 7, so the documented publish command failed on the Windows
    # PowerShell that ships with the OS.
    [IO.File]::WriteAllText((Join-Path $target 'PocketVault.manifest.json'), ($manifest | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
}
catch {
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    throw
}
