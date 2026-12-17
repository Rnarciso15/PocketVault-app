<# Testes locais do instalador por cópia; usam apenas distribuição sintética. #>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$installer = Join-Path (Split-Path -Parent $PSScriptRoot) 'install-desktop.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ("pv-install-tests-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null

function New-Source([string]$Name) {
    $source = Join-Path $root $Name
    New-Item -ItemType Directory -Path $source | Out-Null
    [IO.File]::WriteAllText((Join-Path $source 'PocketVault.App.exe'), 'synthetic executable')
    $file = Get-Item (Join-Path $source 'PocketVault.App.exe')
    $manifest = [ordered]@{ product = 'PocketVault'; runtime = 'win-x64'; selfContained = $true; files = @([ordered]@{
        path = 'PocketVault.App.exe'; bytes = $file.Length; sha256 = (Get-FileHash $file.FullName -Algorithm SHA256).Hash }) }
    [IO.File]::WriteAllText((Join-Path $source 'PocketVault.manifest.json'), ($manifest | ConvertTo-Json -Depth 4))
    return $source
}

try {
    $source = New-Source 'source'
    $destination = Join-Path $root 'installed'
    & $installer -SourcePath $source -InstallPath $destination
    if (-not (Test-Path (Join-Path $destination 'PocketVault.App.exe'))) { throw 'A instalação válida falhou.' }

    $tampered = New-Source 'tampered'
    [IO.File]::AppendAllText((Join-Path $tampered 'PocketVault.App.exe'), 'changed')
    $failed = $false
    try { & $installer -SourcePath $tampered -InstallPath (Join-Path $root 'rejected') } catch { $failed = $true }
    if (-not $failed) { throw 'O instalador aceitou uma distribuição adulterada.' }

    $failed = $false
    try { & $installer -SourcePath $source -InstallPath $source } catch { $failed = $true }
    if (-not $failed) { throw 'O instalador aceitou origem e destino iguais.' }

    $unsafe = New-Source 'unsafe'
    $manifest = Get-Content -LiteralPath (Join-Path $unsafe 'PocketVault.manifest.json') -Raw
    [IO.File]::WriteAllText((Join-Path $unsafe 'PocketVault.manifest.json'), $manifest.Replace('PocketVault.App.exe', 'C:escape.exe'))
    $failed = $false
    try { & $installer -SourcePath $unsafe -InstallPath (Join-Path $root 'unsafe-rejected') } catch { $failed = $true }
    if (-not $failed) { throw 'O instalador aceitou um caminho de manifesto dependente de drive.' }

    $failed = $false
    try { & $installer -SourcePath $source -InstallPath (Join-Path $env:ProgramFiles 'PocketVault-test-rejected') } catch { $failed = $true }
    if (-not $failed) { throw 'O instalador aceitou Program Files como destino.' }
    Write-Host '5 verificacoes passaram, 0 falhas.'
}
finally {
    if (Test-Path $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
