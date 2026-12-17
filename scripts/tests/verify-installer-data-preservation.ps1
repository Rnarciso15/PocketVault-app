[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Initialize', 'Verify', 'Cleanup')]
    [string]$Action
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# O fixture usa apenas texto público sintético em subpastas exclusivas de teste.
$dataRoot = Join-Path $env:LOCALAPPDATA 'PocketVault/data/installer-distribution-test'
$configRoot = Join-Path $env:LOCALAPPDATA 'PocketVault/config/installer-distribution-test'
$manifestPath = Join-Path $env:TEMP 'PocketVault-installer-distribution-test-hashes.json'
$fixtures = @(
    [pscustomobject]@{ Path = Join-Path $dataRoot 'synthetic-vault-marker.txt'; Content = 'PocketVault installer test marker; synthetic; no credentials.' },
    [pscustomobject]@{ Path = Join-Path $configRoot 'synthetic-settings-marker.txt'; Content = 'PocketVault installer test settings marker; synthetic; no personal settings.' }
)

switch ($Action) {
    'Initialize' {
        foreach ($fixture in $fixtures) {
            $directory = Split-Path -Parent $fixture.Path
            if (Test-Path -LiteralPath $directory) { throw "A pasta reservada já existe; não será sobrescrita: $directory" }
            New-Item -ItemType Directory -Path $directory | Out-Null
            [IO.File]::WriteAllText($fixture.Path, $fixture.Content, [Text.UTF8Encoding]::new($false))
        }
        $hashes = foreach ($fixture in $fixtures) {
            [pscustomobject]@{
                RelativeName = [IO.Path]::GetFileName($fixture.Path)
                Sha256 = (Get-FileHash -LiteralPath $fixture.Path -Algorithm SHA256).Hash.ToLowerInvariant()
                Root = if ($fixture.Path.StartsWith($dataRoot, [StringComparison]::OrdinalIgnoreCase)) { 'data' } else { 'config' }
            }
        }
        [IO.File]::WriteAllText($manifestPath, (ConvertTo-Json -InputObject @($hashes) -Depth 3), [Text.UTF8Encoding]::new($false))
        Write-Output 'Marcadores sintéticos criados. Guardar o manifesto de hash e continuar o ensaio na VM descartável.'
    }
    'Verify' {
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'Não existe manifesto do fixture; executar Initialize primeiro na VM.' }
        $expected = @(Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json)
        if ($expected.Count -ne 2) { throw 'O manifesto do fixture não tem o formato esperado.' }
        foreach ($entry in $expected) {
            $base = if ($entry.Root -eq 'data') { $dataRoot } elseif ($entry.Root -eq 'config') { $configRoot } else { throw 'Raiz de fixture inválida.' }
            $path = Join-Path $base $entry.RelativeName
            if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Marcador sintético ausente: $($entry.Root)/$($entry.RelativeName)" }
            $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actual -ne $entry.Sha256) { throw "Hash divergente no marcador sintético: $($entry.Root)/$($entry.RelativeName)" }
        }
        Write-Output 'PASS: os hashes dos dois marcadores sintéticos coincidem.'
    }
    'Cleanup' {
        foreach ($directory in @($dataRoot, $configRoot)) {
            if (Test-Path -LiteralPath $directory -PathType Container) {
                $resolved = (Resolve-Path -LiteralPath $directory).Path.TrimEnd('\')
                if ($resolved -notin @($dataRoot, $configRoot)) { throw 'O caminho resolvido não corresponde à pasta fixa de teste.' }
                Remove-Item -LiteralPath $resolved -Recurse -Force
            }
        }
        if (Test-Path -LiteralPath $manifestPath -PathType Leaf) { Remove-Item -LiteralPath $manifestPath -Force }
        Write-Output 'Fixture sintético removido das pastas reservadas.'
    }
}
