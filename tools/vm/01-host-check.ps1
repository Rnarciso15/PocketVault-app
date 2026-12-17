# Verificacao SOMENTE LEITURA do anfitriao (sem administrador). Nada e alterado.
$ErrorActionPreference = 'Continue'
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
$admin = ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$hvAdmins = (whoami /groups) -match 'Hyper-V Administrators'
[pscustomobject]@{
  Elevado             = $admin
  GrupoHyperVAdmins   = [bool]$hvAdmins
  HyperVServicoVmms   = (Get-Service vmms -ErrorAction SilentlyContinue).Status
  HypervisorPresente  = (Get-CimInstance Win32_ComputerSystem).HypervisorPresent
  RamLivreGB          = [math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,1)
  DiscoLivreCGB       = [math]::Round((Get-PSDrive C).Free/1GB,1)
  GetVmPermitido      = [bool](try { Get-VM -ErrorAction Stop | Out-Null; $true } catch { $false })
} | Format-List
Write-Host 'Requisitos da VM: >= 4 GB RAM, >= 60 GB disco, ISO Windows 11 (avaliacao ou licenciada).'
