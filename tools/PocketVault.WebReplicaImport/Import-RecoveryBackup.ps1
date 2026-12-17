#Requires -Version 5.1
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string] $BackupPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSCommandPath
$backup = [IO.Path]::GetFullPath($BackupPath)
if (-not (Test-Path -LiteralPath $backup -PathType Leaf)) { throw 'Backup file was not found.' }

& (Join-Path $root 'PocketVault.WebReplicaImport.exe') --backup $backup --output 'replica\vault.json'
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host 'Encrypted recovery replica is ready in replica\vault.json.' -ForegroundColor Green
Write-Host 'Restart the IIS application, then register the authenticator at the configured HTTPS Tailscale URL.'
