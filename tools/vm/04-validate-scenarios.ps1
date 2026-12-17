<#
 EXECUTAR DENTRO DA VM. Cenarios do plano de validacao MSIX, com dados SINTETICOS.
 Antes de cada cenario critico: Checkpoint-VM no anfitriao (ver docs/msix-vm-validation-2026-12-06.md).
 Este script so automatiza as partes verificaveis por linha de comandos; as
 interativas (criar cofre, desbloquear) ficam descritas no documento.
#>
param(
  [Parameter(Mandatory)][ValidateSet('Install','Uninstall','Update','Env','Paths','Wack')]$Scenario,
  [string]$Msix = 'C:\pvtest\PocketVault-teste-assinado.msix',
  [string]$MsixNew = 'C:\pvtest\PocketVault-teste-assinado-nova.msix',
  [string]$Family = 'PocketVault.PocketVault'
)
$ErrorActionPreference = 'Stop'
function Get-Pkg { Get-AppxPackage -Name $Family }
switch ($Scenario) {
  'Install'   { Add-AppxPackage -Path $Msix; Get-Pkg | Select-Object Name,Version,InstallLocation,PackageFamilyName | Format-List }
  'Update'    { Add-AppxPackage -Path $MsixNew -ForceUpdateFromAnyVersion:$false; Get-Pkg | Select-Object Version | Format-List }
  'Uninstall' {
    $root = Join-Path $env:USERPROFILE 'PocketVault'
    $before = if (Test-Path $root) { (Get-ChildItem $root -Recurse -File | Get-FileHash).Hash } else { @() }
    Get-Pkg | Remove-AppxPackage
    $after = if (Test-Path $root) { (Get-ChildItem $root -Recurse -File | Get-FileHash).Hash } else { @() }
    "Ficheiros antes/depois: $($before.Count)/$($after.Count); identicos: $((Compare-Object $before $after).Count -eq 0)"
    "Raiz do cofre preservada apos desinstalar: $(Test-Path $root)"
  }
  'Paths'     { "Raiz esperada empacotada: $env:USERPROFILE\PocketVault"; Get-ChildItem "$env:USERPROFILE\PocketVault" -Recurse -ErrorAction SilentlyContinue | Select-Object FullName,Length
                "Legado intacto: $(Test-Path "$env:LOCALAPPDATA\PocketVault")" }
  'Env'       {
    # Canal Store: a ligacao de apoio tem de permanecer oculta mesmo com variaveis de ambiente.
    [Environment]::SetEnvironmentVariable('POCKETVAULT_SUPPORT_LINK','visible','User')
    Write-Host 'Variavel POCKETVAULT_SUPPORT_LINK=visible definida (utilizador). Abrir a app pela lista Iniciar e confirmar MANUALMENTE que a ligacao Buy Me a Coffee NAO aparece; depois remover com:'
    Write-Host "[Environment]::SetEnvironmentVariable('POCKETVAULT_SUPPORT_LINK',`$null,'User')"
  }
  'Wack'      {
    $wack = 'C:\Program Files (x86)\Windows Kits\10\App Certification Kit\appcert.exe'
    if (-not (Test-Path $wack)) { throw 'WACK nao instalado (componente do Windows SDK).' }
    $pkg = (Get-Pkg).PackageFullName
    & $wack reset
    & $wack test -packagefullname $pkg -reportoutputpath C:\pvtest\wack-report.xml
    Write-Host 'Relatorio: C:\pvtest\wack-report.xml'
  }
}
