<# Prepara o compilador Inno Setup 7.1.0 x64 num diretório temporário isolado. #>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DestinationPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'O compilador Inno Setup só pode ser preparado em Windows.' }

$target = [IO.Path]::GetFullPath($DestinationPath).TrimEnd('\')
if (Test-Path -LiteralPath $target) { throw 'A pasta de destino já existe; escolha uma pasta temporária nova.' }
$source = [Uri]'https://github.com/jrsoftware/issrc/releases/download/is-7_1_0/innosetup-7.1.0-x64.exe'
$installerPath = Join-Path $env:TEMP ("PocketVault-InnoSetup-7.1.0-{0}.exe" -f [Guid]::NewGuid().ToString('N'))

try {
    Invoke-WebRequest -Uri $source -OutFile $installerPath
    $signature = Get-AuthenticodeSignature -LiteralPath $installerPath
    $signerName = if ($null -ne $signature.SignerCertificate) {
        $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    } else { '' }
    if ($signature.Status -ne [Management.Automation.SignatureStatus]::Valid -or $signerName -ne 'Pyrsys B.V.') {
        throw 'O compilador transferido não tem assinatura Authenticode válida do fornecedor oficial esperado.'
    }
    $fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($installerPath).ProductVersion
    if ($fileVersion -notmatch '^7\.1\.0(?:\b|\s|$)') { throw 'O instalador transferido não corresponde à versão fixada 7.1.0.' }

    $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /DIR="' + $target + '"'
    $process = Start-Process -FilePath $installerPath -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "A instalação temporária do compilador terminou com o código $($process.ExitCode)." }
    $compiler = Join-Path $target 'ISCC.exe'
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'A instalação não produziu ISCC.exe no destino esperado.' }
    $compilerOutput = & $compiler --version
    $compilerExitCode = $LASTEXITCODE
    $compilerVersion = ([string]($compilerOutput | Select-Object -First 1)).Trim()
    if ($compilerExitCode -ne 0 -or $compilerVersion -notmatch '^7\.1\.0(?:\b|\s|$)') { throw 'A versão instalada do ISCC não corresponde à versão 7.1.0.' }
    Write-Output $compiler
}
finally {
    if (Test-Path -LiteralPath $installerPath -PathType Leaf) { Remove-Item -LiteralPath $installerPath -Force }
}
