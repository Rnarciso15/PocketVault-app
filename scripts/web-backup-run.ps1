[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('status', 'acquire', 'package', 'verify', 'restore-check', 'retention', 'import-bak')]
    [string] $Command,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string] $ConfigPath,

    [switch] $Apply,

    [string] $ToolPath,

    # Só para import-bak (ADR-0099): .bak descarregado do painel, instante UTC de geração (ISO 8601 com Z), SHA-256 e pasta de blocos opcionais.
    [string] $BakPath,
    [string] $ExportedUtc,
    [string] $Sha256,
    [string] $DocumentsDir
)

$ErrorActionPreference = 'Stop'
if ($Apply -and $Command -ne 'retention') {
    [Console]::Error.WriteLine('[ARGUMENT_INVALID] --apply is supported only for retention.')
    exit 2
}

if ([string]::IsNullOrWhiteSpace($ToolPath)) {
    $ToolPath = Join-Path $PSScriptRoot '..\tools\PocketVault.WebBackup\bin\Release\net10.0\PocketVault.WebBackup.exe'
}
$ToolPath = [IO.Path]::GetFullPath($ToolPath)
if (-not (Test-Path -LiteralPath $ToolPath -PathType Leaf)) {
    [Console]::Error.WriteLine('[TOOL_UNAVAILABLE] Build the PocketVault.WebBackup tool first or pass -ToolPath.')
    exit 3
}

if ($Command -ne 'import-bak' -and ($BakPath -or $ExportedUtc -or $Sha256 -or $DocumentsDir)) {
    [Console]::Error.WriteLine('[ARGUMENT_INVALID] -BakPath, -ExportedUtc, -Sha256 and -DocumentsDir are supported only for import-bak.')
    exit 2
}

$arguments = @($Command, '--config', [IO.Path]::GetFullPath($ConfigPath))
if ($Apply) { $arguments += '--apply' }
if ($Command -eq 'import-bak') {
    if (-not $BakPath -or -not $ExportedUtc) {
        [Console]::Error.WriteLine('[ARGUMENT_INVALID] import-bak requires -BakPath and -ExportedUtc.')
        exit 2
    }
    $arguments += @('--bak', [IO.Path]::GetFullPath($BakPath), '--exported-utc', $ExportedUtc)
    if ($Sha256) { $arguments += @('--sha256', $Sha256) }
    if ($DocumentsDir) { $arguments += @('--documents-dir', [IO.Path]::GetFullPath($DocumentsDir)) }
}
& $ToolPath @arguments
$toolExitCode = $LASTEXITCODE
if ($null -eq $toolExitCode) { $toolExitCode = 0 }
exit $toolExitCode
