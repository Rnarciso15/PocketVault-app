# Gera o ZIP do pacote de revisão (sem dados reais). Uso: .\build-package.ps1 -Out C:\caminho\pacote.zip
param([Parameter(Mandatory)][string]$Out)
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$stage = Join-Path ([IO.Path]::GetTempPath()) ("pv-review-" + [guid]::NewGuid())
New-Item -ItemType Directory $stage | Out-Null
Copy-Item "$root\docs\web-recovery-kit-review-package\*" $stage -Exclude build-package.ps1
foreach ($f in 'docs\decisions\ADR-0103-*.md','docs\decisions\ADR-0064-account-recovery-and-vault-crypto-isolation.md','docs\web-recovery-kit-review-2026-12-05.md') { Copy-Item "$root\$f" $stage }
$poc = Join-Path $stage 'poc'
robocopy "$root\experiments\PocketVault.WebRecoveryKitPoc" $poc /E /XD bin obj node_modules /NFL /NDL /NJH /NJS | Out-Null
if (Test-Path $Out) { Remove-Item $Out }
Compress-Archive -Path "$stage\*" -DestinationPath $Out
Remove-Item $stage -Recurse -Force
Write-Host "Criado $Out"
