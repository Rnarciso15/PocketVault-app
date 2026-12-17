#Requires -Version 5.1
<#
Starts a local HTTPS smoke-test only. Production access must use the IIS/Tailscale binding
documented in DEPLOY-G4.md; this command is not an Internet-facing server setup.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSCommandPath
if (-not (Test-Path -LiteralPath (Join-Path $root 'replica\vault.json') -PathType Leaf)) {
    throw 'Run .\Import-RecoveryBackup.ps1 first.'
}

$env:ASPNETCORE_ENVIRONMENT = 'Production'
& (Join-Path $root 'PocketVault.Web.exe') --urls 'https://localhost:8443' --VaultReplica:Path='replica/vault.json'
