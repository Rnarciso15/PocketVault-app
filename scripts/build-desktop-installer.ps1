<#
.SYNOPSIS
    Valida e constrói o PocketVaultSetup.exe self-contained para Windows x64.
.DESCRIPTION
    Executa a validação Release, publica a aplicação, compila o instalador Inno Setup
    diretamente a partir do payload e gera SHA-256 e metadados. Não instala, assina ou publica.
    ADR-0092: projeto académico, instalador deliberadamente sem Authenticode (SmartScreen pode avisar).
    O instalador inclui LICENSE, NOTICE e THIRD-PARTY-NOTICES (ver installer/PocketVaultSetup.iss).
    Não requer PostgreSQL: a Web usa SQL Server e os testes .NET têm fixtures próprias descartáveis.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')]
    [string]$Version = '0.5.2-alpha.1',
    [string]$InnoCompilerPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Construir o instalador Desktop requer Windows.' }
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path.TrimEnd('\')
$target = [IO.Path]::GetFullPath($OutputPath).TrimEnd('\')
if ($target.Equals($projectRoot, [StringComparison]::OrdinalIgnoreCase) -or $target.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'A saída tem de ficar fora do repositório.'
}
if (Test-Path -LiteralPath $target) { throw 'O destino já existe. Escolher uma pasta nova para preservar artefactos anteriores.' }

if ([string]::IsNullOrWhiteSpace($InnoCompilerPath)) {
    $candidate = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($candidate) { $InnoCompilerPath = $candidate.Source }
    if ([string]::IsNullOrWhiteSpace($InnoCompilerPath)) {
        $candidates = @(
            (Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 7/ISCC.exe'),
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7/ISCC.exe'),
            (Join-Path $env:ProgramFiles 'Inno Setup 7/ISCC.exe')
        )
        $InnoCompilerPath = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    }
}
if ([string]::IsNullOrWhiteSpace($InnoCompilerPath) -or -not (Test-Path -LiteralPath $InnoCompilerPath -PathType Leaf)) {
    throw ('Não foi encontrado o compilador Inno Setup 7 (ISCC.exe); nada foi construído nem instalado. ' +
        'Passo para o proprietário (decisão dele, licença em installer/README.md): instalar o Inno Setup 7.1.0 x64 ' +
        'oficial (https://jrsoftware.org/isdl.php) ou, sem instalação global, executar ' +
        "'./scripts/install-inno-setup.ps1 -DestinationPath <pasta-temporária>' e voltar a correr este script com " +
        '-InnoCompilerPath <pasta-temporária>\ISCC.exe.')
}
$compiler = (Resolve-Path -LiteralPath $InnoCompilerPath).Path
$compilerVersionOutput = & $compiler --version
if ($LASTEXITCODE -ne 0) { throw 'Não foi possível obter a versão do compilador Inno Setup.' }
$compilerVersion = ([string]$compilerVersionOutput | Select-Object -First 1).Trim()
if ($compilerVersion -notmatch '^7\.1\.0(?:\b|\s|$)') { throw 'A build reproduzível requer Inno Setup 7.1.0 x64.' }

$versionPrefix = $Version.Split('-', 2)[0]
$numbers = @($versionPrefix.Split('.') | ForEach-Object { [int]$_ })
if ($numbers.Count -ne 3 -or $numbers[0] -gt 255 -or $numbers[1] -gt 255 -or $numbers[2] -gt 65535) {
    throw 'A versão excede os limites de versão do Windows.'
}

New-Item -ItemType Directory -Path $target | Out-Null
try {
    Push-Location $projectRoot
    try {
        dotnet restore
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore falhou.' }
        dotnet build PocketVault.slnx --configuration Release -m:1
        if ($LASTEXITCODE -ne 0) { throw 'O build Release da solução falhou.' }
        dotnet test PocketVault.slnx --configuration Release --no-build -m:1
        if ($LASTEXITCODE -ne 0) { throw 'Os testes Release .NET falharam.' }
        node --test marketing/tests/*.test.cjs
        if ($LASTEXITCODE -ne 0) { throw 'Os testes da landing page falharam.' }
        & (Join-Path $PSScriptRoot 'tests/installer-distribution-policy.tests.ps1')
        if ($LASTEXITCODE -ne 0) { throw 'Os testes de política de distribuição falharam.' }
    }
    finally { Pop-Location }

    $payload = Join-Path $target 'payload'
    & (Join-Path $PSScriptRoot 'publish-portable.ps1') -OutputPath $payload -Version $Version
    if ($LASTEXITCODE -ne 0) { throw 'A publicação win-x64 self-contained falhou.' }
    $verification = & (Join-Path $PSScriptRoot 'verify-portable-authenticode.ps1') -Path $payload -AllowUnsigned
    if ($verification.Mode -ne 'unsigned') { throw 'O payload PocketVault tem de permanecer sem assinatura Authenticode.' }

    $distribution = Join-Path $target 'distribution'
    New-Item -ItemType Directory -Path $distribution | Out-Null
    $issPath = Join-Path $projectRoot 'installer/PocketVaultSetup.iss'
    $compilerArguments = @(
        "/DAppVersion=$Version",
        "/DFileVersion=$versionPrefix.0",
        "/DPayloadPath=$payload",
        "/DSetupOutputDir=$distribution",
        $issPath
    )
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw 'A compilação Inno Setup falhou.' }

    $setup = Join-Path $distribution 'PocketVaultSetup.exe'
    if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'A compilação não produziu PocketVaultSetup.exe.' }
    $setupInfo = [IO.File]::ReadAllBytes($setup)
    if ($setupInfo.Length -lt 256 -or $setupInfo[0] -ne 0x4D -or $setupInfo[1] -ne 0x5A) { throw 'O setup não é um executável PE válido.' }
    $peOffset = [BitConverter]::ToInt32($setupInfo, 0x3c)
    if ($peOffset -lt 0 -or $peOffset + 6 -gt $setupInfo.Length -or [BitConverter]::ToUInt16($setupInfo, $peOffset + 4) -ne 0x8664) { throw 'O setup gerado não tem arquitetura x64.' }
    if ((Get-AuthenticodeSignature -LiteralPath $setup).Status -ne [Management.Automation.SignatureStatus]::NotSigned) {
        throw 'O setup deve ser entregue sem assinatura Authenticode. Não são usados certificados de teste.'
    }

    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    $sidecarPath = Join-Path $distribution 'PocketVaultSetup.exe.sha256'
    [IO.File]::WriteAllText($sidecarPath, "$hash  PocketVaultSetup.exe`n", [Text.UTF8Encoding]::new($false))
    $sidecarContent = (Get-Content -LiteralPath $sidecarPath -Raw).Trim()
    if ($sidecarContent -notmatch "^$hash\s+PocketVaultSetup\.exe$") { throw 'O sidecar SHA-256 não corresponde ao setup.' }
    if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw 'A validação final SHA-256 falhou.' }

    $gitCommit = (git -C $projectRoot rev-parse HEAD | Out-String).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível identificar o commit de origem.' }
    $gitStatus = git -C $projectRoot status --porcelain
    $record = [ordered]@{
        product = 'PocketVault'
        version = $Version
        runtime = 'win-x64'
        selfContained = $true
        installer = 'Inno Setup 7 x64 direct payload installer'
        buildTool = "Inno Setup $compilerVersion x64"
        authenticode = 'unsigned'
        smartScreenMayWarn = $true
        sha256 = $hash
        sourceCommit = $gitCommit
        sourceDirty = -not [string]::IsNullOrWhiteSpace(($gitStatus | Out-String))
        generatedUtc = [DateTime]::UtcNow.ToString('O')
        releaseApproved = $false
        publicationApproved = $false
        officialDomainPath = '/downloads/PocketVaultSetup.exe'
        distributionPolicy = 'ADR-0092 academic project, unsigned by decision, not published'
        includesLicenseFiles = @('LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES')
    }
    [IO.File]::WriteAllText((Join-Path $distribution 'setup-build.json'), ($record | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
    Write-Host "Setup PocketVault local: $setup"
    Write-Host "SHA-256: $hash"
    Write-Host 'Authenticode: unsigned (o Windows SmartScreen poderá apresentar avisos).'
    Write-Host 'O artefacto não está aprovado para distribuição pública.'
}
catch {
    # Mantém o diretório de diagnóstico local para permitir inspeção da compilação falhada.
    throw
}
