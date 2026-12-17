#Requires -Version 5.1
<#
.SYNOPSIS
    Starts PocketVault Web for development on https://localhost:7083.

.DESCRIPTION
    Cookies marked Secure and the installable app both need HTTPS, so this always uses the 'https'
    launch profile. It needs an explicitly provisioned local SQL Server development database and
    the secrets (scripts/web-dev-secrets.ps1) to exist first, and says so if they do not.

    The development replica supplies the authenticated VaultHeader, and its VaultId is written
    into the database when the first authenticator is registered. A new replica means a new VaultId,
    which strands that account and every record. So the canonical copy lives in
    artifacts/web-dev/, where 'dotnet clean' cannot reach it, and is generated only when it is
    missing. Each start copies it next to the host, the only place the host will read it from.

.PARAMETER NoBuild
    Skip the Release build, when it has just been done.
#>
param([switch] $NoBuild)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root

if (-not $NoBuild) {
    dotnet build PocketVault.slnx --configuration Release -m:1 --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# Only the key names are read; the values stay out of the console.
$configured = @(dotnet user-secrets list --project src/PocketVault.Web 2>$null | ForEach-Object { ($_ -split ' = ', 2)[0].Trim() })
foreach ($required in 'ConnectionStrings:PocketVaultAuth', 'PocketVault:Auth:OwnerBootstrapCode', 'PocketVault:Auth:OwnerBootstrapCodeExpiresUtc') {
    if ($configured -notcontains $required) {
        Write-Host "Missing development secret '$required'. Run scripts/web-dev-secrets.ps1 first." -ForegroundColor Red
        exit 1
    }
}

$canonical = Join-Path $root 'artifacts\web-dev\development-vault.json'
if (-not (Test-Path $canonical)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $canonical) | Out-Null
    dotnet run --project tools/PocketVault.WebDevelopmentReplica --configuration Release --no-build -- --output $canonical
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host 'A new development replica was created. If an authenticator was already registered against an' -ForegroundColor Yellow
    Write-Host 'earlier one, reset the approved local SQL Server development database and register it again.' -ForegroundColor Yellow
}

$served = Join-Path $root 'src\PocketVault.Web\bin\Release\net10.0\replica\development-vault.json'
New-Item -ItemType Directory -Force -Path (Split-Path $served) | Out-Null
Copy-Item -Path $canonical -Destination $served -Force

dotnet run --no-build --configuration Release --project src/PocketVault.Web --launch-profile https -- --VaultReplica:Path=replica/development-vault.json
exit $LASTEXITCODE
