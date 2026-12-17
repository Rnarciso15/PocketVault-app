<# Valida build privado separado da publicação pública de binários aprovados. #>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$build = [IO.File]::ReadAllText((Join-Path $root '.github/workflows/release.yml'))
$publish = [IO.File]::ReadAllText((Join-Path $root '.github/workflows/publish-desktop-release.yml'))

if ($build -notmatch '(?ms)^on:\r?\n  workflow_dispatch:' -or $build -match '(?m)^\s*push:\s*$|(?m)^\s*tags:\s*$') { throw 'O build tem de ser manual e nunca publicado automaticamente por tag.' }
if ($build -notmatch '(?ms)^  build:.*?^    permissions:\r?\n      contents: read' -or $build -match 'contents:\s*write|POCKETVAULT_DOWNLOADS_TOKEN|gh release create') { throw 'O build privado só pode ler o repositório e produzir um artifact para revisão.' }
if ($build -notmatch 'build-desktop-installer\.ps1' -or $build -notmatch 'install-inno-setup\.ps1' -or $build -notmatch 'retention-days: 30') { throw 'O build deve preparar Inno fixado e conservar o artifact para revisão.' }
if ($build -notmatch 'REQUESTED_VERSION:.*inputs\.version' -or $build -notmatch 'MAJOR\.MINOR\.PATCH') { throw 'A versão tem de ser validada no workflow de build.' }

if ($publish -notmatch '(?ms)^on:\r?\n  workflow_dispatch:' -or $publish -notmatch '(?s)inputs:\s*\r?\n\s+version:.*?buildRunId:') { throw 'A publicação exige dispatch manual com versão e ID de build revisto.' }
if ($publish -notmatch "vars\.POCKETVAULT_RELEASE_APPROVED == 'true'" -or $publish -notmatch 'POCKETVAULT_DOWNLOADS_REPOSITORY' -or $publish -notmatch 'secrets\.POCKETVAULT_DOWNLOADS_TOKEN') { throw 'A publicação deve exigir aprovação e destino binário separado.' }
if ($publish -notmatch 'manifestBase64:' -or $publish -notmatch 'signatureBase64:' -or $publish -notmatch 'vars\.POCKETVAULT_UPDATE_PUBLIC_KEY' -or $publish -notmatch 'check-key' -or $publish -notmatch 'PocketVaultUpdate\.json\.sig') { throw 'A publicação tem de exigir manifesto/assinatura offline e a chave pública fixada no cliente.' }
if ($publish -notmatch 'UpdateManifestSigner\.csproj' -or $publish -notmatch '\$packageUrl' -or $publish -notmatch 'PocketVaultUpdate\.json') { throw 'O manifesto tem de ser verificado contra a versão e o asset da mesma release.' }
if ($publish -notmatch 'Validate requested version' -or $publish -notmatch 'RELEASE_VERSION -notmatch' -or $publish -notmatch 'git/ref/tags/\$tag') { throw 'A publicação deve validar versão antes do download e impedir reutilização de tags.' }
if (-not $publish.Contains("RELEASE_VERSION -notmatch '^\d+\.\d+\.\d+$'") -or $publish -match '--prerelease') { throw 'A publicação pública deve aceitar apenas uma versão estável sem sufixo prerelease.' }
if ($publish -notmatch 'actions/download-artifact' -or $publish -notmatch 'run-id:.*inputs\.buildRunId' -or $publish -notmatch 'actions: read') { throw 'A publicação só pode receber o artifact de um run identificado e bem-sucedido.' }
if ($publish -notmatch 'workflow_dispatch' -or $publish -notmatch 'conclusion -ne .success.' -or $publish -notmatch 'head_branch -ne \$env:DEFAULT_BRANCH' -or $publish -notmatch 'head_sha -ne \$env:GITHUB_SHA' -or $publish -notmatch '\.github/workflows/release\.yml') { throw 'O run de origem tem de ser um build bem-sucedido do mesmo commit da branch default.' }
if ($publish -notmatch "-ne 'PUBLIC'" -or $publish -notmatch 'DOWNLOADS_REPOSITORY -ieq \$env:GITHUB_REPOSITORY') { throw 'O destino tem de ser público e separado do código privado.' }
if ($publish -notmatch 'Get-FileHash.*SHA256' -or $publish -notmatch 'PocketVaultSetup\.exe\.sha256' -or $publish -notmatch 'Status\]::NotSigned') { throw 'O publisher deve verificar o SHA-256 e confirmar a ausência de Authenticode.' }
if ($publish -notmatch 'sourceDirty -ne \$false' -or $publish -notmatch 'sourceCommit -ne \$run\.head_sha' -or $publish -notmatch 'releaseApproved -ne \$false') { throw 'O artifact tem de corresponder a uma origem limpa, identificada e ainda não aprovada.' }
if ($publish -notmatch "'release', 'create'" -or $publish -notmatch '& gh @arguments' -or $publish -match 'Set-AuthenticodeSignature|AUTHENTICODE_|release-signing' -or $publish -match '(?m)^\s+contents:\s+write\s*$') { throw 'A publicação manual deve publicar artefactos unsigned sem escrever no repositório privado nem exigir assinatura.' }
if ([regex]::Matches($publish, '(?m)^\s+contents:\s+write\s*$').Count -gt 0) { throw 'O GitHub token do repositório de código não pode receber contents:write.' }

$distributionDocs = [IO.File]::ReadAllText((Join-Path $root 'docs/desktop-installation.md'))
if ($distributionDocs -notmatch '(?is)PocketVault\.org/downloads/PocketVaultSetup\.exe' -or $distributionDocs -notmatch '(?is)SmartScreen.*(poderá|pode).*(aviso|avisos)') { throw 'A documentação deve explicar o URL oficial e o aviso SmartScreen.' }
$webConfig = [IO.File]::ReadAllText((Join-Path $root 'marketing/downloads/web.config'))
# ADR-0092 (2026-11-17): enquanto não houver instalador académico publicado e verificado, o URL oficial responde 404
# e nunca redireciona para um binário (nem para o asset beta histórico). Ao publicar, este teste é atualizado no mesmo commit.
if ($webConfig -notmatch 'statusCode="404"' -or $webConfig -notmatch 'Academic installer not published') { throw 'Sem instalador publicado, o URL oficial tem de responder 404 (Academic installer not published).' }
if ($webConfig -match '(?i)type="Redirect"|PocketVault-Downloads|github\.com') { throw 'O URL oficial não pode redirecionar para um binário enquanto o instalador académico não estiver publicado e verificado.' }

foreach ($workflow in @($build, $publish)) {
    $lines = $workflow -split "`r?`n"
    for ($index = 0; $index -lt $lines.Length; $index++) {
        if ($lines[$index] -notmatch '^(?<indent>\s*)run:\s*\|\s*$') { continue }
        $indent = $Matches.indent.Length
        $scriptLines = [Collections.Generic.List[string]]::new()
        for ($next = $index + 1; $next -lt $lines.Length; $next++) {
            if ($lines[$next].Trim().Length -eq 0) { $scriptLines.Add(''); continue }
            $leading = ([regex]::Match($lines[$next], '^\s*')).Length
            if ($leading -le $indent) { break }
            $scriptLines.Add($lines[$next].Substring([Math]::Min($indent + 2, $lines[$next].Length)))
        }
        $scriptText = [regex]::Replace(($scriptLines -join "`n"), '\$\{\{.*?\}\}', 'EXPRESSION')
        $tokens = $null
        $parseErrors = $null
        [System.Management.Automation.Language.Parser]::ParseInput($scriptText, [ref]$tokens, [ref]$parseErrors) | Out-Null
        if ($parseErrors.Count -gt 0) { throw ('Erro de sintaxe PowerShell num bloco run: ' + (($parseErrors | ForEach-Object Message) -join '; ')) }
    }
}

Write-Output 'PASS: build unsigned e publicação manual isolada, com aprovação e verificação de integridade.'
