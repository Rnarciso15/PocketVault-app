<#
 REQUER ADMINISTRADOR (ou grupo "Hyper-V Administrators"). Cria a VM dedicada
 "PocketVault-Test" (geracao 2, TPM virtual, Secure Boot, rede Default Switch
 NAT) e o checkpoint "00-so-instalado" quando o Windows estiver instalado.
 Nunca monta pastas do anfitriao com dados pessoais nem o cofre real.
#>
param(
  [Parameter(Mandatory)][string]$IsoPath,
  [string]$VmName = 'PocketVault-Test',
  [string]$VmRoot = 'D:\VMs',
  [int]$MemoryGB = 6, [int]$DiskGB = 80, [int]$Cpus = 4
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $IsoPath)) { throw "ISO nao encontrado: $IsoPath" }
New-Item -ItemType Directory -Force -Path "$VmRoot\$VmName" | Out-Null
$vhd = "$VmRoot\$VmName\$VmName.vhdx"
New-VM -Name $VmName -Generation 2 -MemoryStartupBytes ($MemoryGB*1GB) `
  -NewVHDPath $vhd -NewVHDSizeBytes ($DiskGB*1GB) -SwitchName 'Default Switch' -Path $VmRoot | Out-Null
Set-VM -Name $VmName -ProcessorCount $Cpus -AutomaticCheckpointsEnabled $false -CheckpointType Standard
Set-VMFirmware -VMName $VmName -EnableSecureBoot On
Set-VMKeyProtector -VMName $VmName -NewLocalKeyProtector
Enable-VMTPM -VMName $VmName
Add-VMDvdDrive -VMName $VmName -Path $IsoPath
$dvd = Get-VMDvdDrive -VMName $VmName
Set-VMFirmware -VMName $VmName -FirstBootDevice $dvd
# Sem integracao de pasta/area de transferencia com o anfitriao: isolamento dos dados pessoais.
# O nome do servico e localizado; identifica-se pelo identificador fixo (Guest Service Interface).
Get-VMIntegrationService -VMName $VmName | Where-Object { $_.Id -match '6C09BB55-D683-4DA0-8931-C9BF705F6480' } | Disable-VMIntegrationService
Start-VM -Name $VmName
Write-Host "VM criada. Instale o Windows 11 (conta local, sem Microsoft), depois execute: Checkpoint-VM -VMName $VmName -SnapshotName '00-so-instalado'"
