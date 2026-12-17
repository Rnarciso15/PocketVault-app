<#
 EXECUTAR DENTRO DA VM (PowerShell como administrador da VM). Prepara o
 sideload com um certificado de TESTE auto-assinado cujo Subject e igual ao
 Publisher do manifesto. Este certificado nunca e usado fora da VM e nao
 substitui a assinatura da Microsoft Store.
#>
param(
  [Parameter(Mandatory)][string]$MsixPath,
  [string]$Publisher = 'CN=9C111DF8-935A-4990-BCCE-EEFA5BB9A6D9',
  [string]$WorkDir = 'C:\pvtest'
)
$ErrorActionPreference = 'Stop'
# R8-B2: este script confia num certificado de TESTE no armazém da máquina; recusa-se fora de uma máquina virtual (por engano no anfitrião).
$model = (Get-CimInstance Win32_ComputerSystem).Model
if ($model -notmatch 'Virtual|VMware|VirtualBox|KVM|QEMU') { throw "Recusado: esta máquina nao parece uma VM (modelo '$model'). Executar so dentro da VM." }
New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature `
  -FriendlyName 'PocketVault TESTE (VM)' -CertStoreLocation 'Cert:\CurrentUser\My' `
  -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3','2.5.29.19={text}')
$cer = Join-Path $WorkDir 'pv-test.cer'
Export-Certificate -Cert $cert -FilePath $cer | Out-Null
Import-Certificate -FilePath $cer -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
# signtool vem do Windows SDK (instalar na VM) ou do pacote NuGet Microsoft.Windows.SDK.BuildTools
$signtool = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe' -ErrorAction SilentlyContinue | Select-Object -Last 1).FullName
if (-not $signtool) { throw 'signtool.exe nao encontrado: instalar o Windows SDK na VM.' }
$signed = Join-Path $WorkDir 'PocketVault-teste-assinado.msix'
Copy-Item $MsixPath $signed -Force
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $signed
if ($LASTEXITCODE) { throw 'Falha ao assinar' }
Write-Host "Pacote de teste assinado: $signed (so valido nesta VM). Crie o checkpoint '01-pronto-para-sideload'."
