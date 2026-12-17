$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path

function Assert-Contains([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -notmatch $Pattern) { throw $Message }
}

$issPath = Join-Path $root 'installer/PocketVaultSetup.iss'
$builderPath = Join-Path $root 'scripts/build-desktop-installer.ps1'
if (-not (Test-Path -LiteralPath $issPath)) { throw 'Falta o script Inno Setup.' }
if (-not (Test-Path -LiteralPath $builderPath)) { throw 'Falta o gerador do PocketVaultSetup.exe.' }
$iss = Get-Content -LiteralPath $issPath -Raw
$builder = Get-Content -LiteralPath $builderPath -Raw
$feedSource = Get-Content -LiteralPath (Join-Path $root 'src/PocketVault.Infrastructure/Updates/HttpUpdateFeed.cs') -Raw
$keyConfigurationSource = Get-Content -LiteralPath (Join-Path $root 'src/PocketVault.Infrastructure/Updates/UpdateSigningKeyConfiguration.cs') -Raw
$e2ePreparation = Get-Content -LiteralPath (Join-Path $root 'scripts/testing/prepare-desktop-update-e2e.ps1') -Raw
$compilerInstallerPath = Join-Path $root 'scripts/install-inno-setup.ps1'
if (-not (Test-Path -LiteralPath $compilerInstallerPath)) { throw 'Falta a preparação reprodutível do compilador Inno Setup.' }
$compilerInstaller = Get-Content -LiteralPath $compilerInstallerPath -Raw

Assert-Contains $feedSource 'public const string ManifestUrl = "https://github\.com/Rnarciso15/PocketVault-Downloads/releases/latest/download/PocketVaultUpdate\.json";' 'O binário distribuível deve manter exclusivamente o feed HTTPS de produção.'
Assert-Contains $keyConfigurationSource 'PinnedPublicKeyBase64 = ""' 'A configuração distribuível deve manter o key ring fechado até aprovação.'
if ($feedSource -match 'POCKETVAULT_E2E|localhost|IsLoopback|UpdateFeedUrl' -or $keyConfigurationSource -match 'POCKETVAULT_E2E|Environment\.GetEnvironmentVariable') {
    throw 'A configuração de teste loopback/chave não pode ser ativável no source de distribuição.'
}
Assert-Contains $e2ePreparation 'GetTempPath\(\)' 'A variante de teste tem de ficar limitada à pasta temporária.'
Assert-Contains $e2ePreparation 'E2E-TEST-ONLY\.txt' 'A cópia modificada tem de ser marcada como não distribuível.'
Assert-Contains $e2ePreparation 'PublicKeyPath' 'A variante só pode pinçar uma chave pública recebida explicitamente.'
Assert-Contains $e2ePreparation "'\.git'" 'A cópia E2E tem de excluir o ficheiro de ligação da worktree Git.'
Assert-Contains $e2ePreparation "'\*\.env\*'" 'A cópia E2E tem de excluir ficheiros .env locais.'
Assert-Contains $e2ePreparation "'secrets\.json'" 'A cópia E2E tem de excluir ficheiros de segredos locais.'
Assert-Contains $e2ePreparation "'\*\.db'" 'A cópia E2E tem de excluir bases de dados locais.'
Assert-Contains $e2ePreparation 'Assert-NoReparsePoints' 'A cópia E2E tem de recusar links e reparse points que possam escapar à árvore da worktree.'

Assert-Contains $iss '(?im)^AppId=\{\{[0-9A-F-]{36}\}\s*$' 'O Inno Setup precisa de um AppId estável entre versões.'
if ($iss -match '(?im)^AppId=\{\{08A279A8-3DE0-4EB5-8D2D-650B2E39E139\}') { throw 'O AppId Inno deve ser distinto do UpgradeCode MSI legado.' }
Assert-Contains $iss '(?im)^SetupArchitecture=x64\s*$' 'O setup deve ser x64.'
Assert-Contains $iss '(?im)^PrivilegesRequired=lowest\s*$' 'A instalação deve ser por utilizador e sem elevação administrativa.'
Assert-Contains $iss '(?im)^Uninstallable=yes\s*$' 'O Inno Setup deve gerir o registo de desinstalação.'
Assert-Contains $iss '(?im)^UsePreviousAppDir=yes\s*$' 'As atualizações devem reutilizar a pasta anterior.'
Assert-Contains $iss '(?im)^UninstallLogMode=append\s*$' 'As atualizações devem acumular os ficheiros no mesmo registo de desinstalação.'
Assert-Contains $iss 'PayloadPath.*recursesubdirs' 'O Inno Setup deve instalar diretamente o payload self-contained.'
Assert-Contains $iss '(?im)^Name: "\{autoprograms\}\\PocketVault"' 'O instalador deve criar atalho no Menu Iniciar.'
Assert-Contains $iss 'Name: "desktopicon"' 'O atalho de ambiente de trabalho deve ser opcional.'
Assert-Contains $iss 'postinstall' 'O assistente deve oferecer o arranque após instalação.'
Assert-Contains $iss 'IsMsiProductInstalled' 'A nova versão deve recusar uma instalação MSI legada para evitar duas entradas de desinstalação.'
Assert-Contains $iss '08A279A8-3DE0-4EB5-8D2D-650B2E39E139' 'A deteção deve usar o UpgradeCode legado conhecido.'
if ($iss -match 'msiexec|MsiPath|UninstallDelete|uninsdelete') { throw 'A nova instalação Inno não deve chamar MSI nem apagar ficheiros fora do payload.' }
if ($iss -match 'AppDataVaultPaths|PocketVault\\data|UninstallDelete') { throw 'A instalação nunca pode gerir ou remover os dados persistentes.' }

Assert-Contains $builder 'Get-FileHash.+SHA256' 'O artefacto final deve ter um hash SHA-256.'
Assert-Contains $builder 'releaseApproved\s*=\s*\$false' 'Uma construção local nunca pode aprovar a distribuição.'
Assert-Contains $builder 'dotnet restore' 'A geração automatizada deve restaurar os projetos.'
Assert-Contains $builder 'dotnet build PocketVault\.slnx --configuration Release -m:1' 'A geração automatizada deve compilar Release sequencialmente.'
Assert-Contains $builder 'dotnet test PocketVault\.slnx --configuration Release --no-build -m:1' 'A geração automatizada deve executar a suite .NET.'
if ($builder -match '(?i)postgres\.exe|POCKETVAULT_TEST_POSTGRES') { throw 'O gerador do instalador não pode procurar nem configurar PostgreSQL.' }
Assert-Contains $builder 'install-inno-setup\.ps1' 'A falta do compilador tem de indicar o passo de instalação ao proprietário.'
Assert-Contains $builder 'nada foi constru.{1,2}do nem instalado' 'A falta do Inno Setup tem de falhar com mensagem clara, sem instalar nada.'
Assert-Contains $builder 'ADR-0092' 'O gerador deve referir a decisão ADR-0092 (sem assinatura, sem publicação).'
Assert-Contains $builder 'publicationApproved\s*=\s*\$false' 'Uma construção local nunca pode aprovar a publicação.'
foreach ($licenseFile in @('LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES')) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $licenseFile) -PathType Leaf)) { throw "Falta $licenseFile na raiz do repositório." }
    Assert-Contains $iss ('(?im)^Source: "\.\.\\' + [regex]::Escape($licenseFile) + '"; DestDir: "\{app\}\\licenses"') "O instalador deve incluir $licenseFile em {app}\licenses."
}
Assert-Contains $builder 'node --test marketing/tests/\*\.test\.cjs' 'A geração automatizada deve testar a landing.'
Assert-Contains $builder 'publish-portable\.ps1' 'A geração deve publicar o payload win-x64 self-contained.'
$publishPortable = Get-Content -LiteralPath (Join-Path $root 'scripts/publish-portable.ps1') -Raw
Assert-Contains $publishPortable '/p:PublishSingleFile=true' 'O payload tem de permitir o handoff do auxiliar fora da pasta substituída.'
Assert-Contains $publishPortable '/p:IncludeNativeLibrariesForSelfExtract=true' 'O auxiliar single-file deve transportar as dependências nativas necessárias.'
Assert-Contains $builder 'authenticode\s*=\s*\x27unsigned\x27' 'Os metadados devem declarar explicitamente a ausência de Authenticode.'
Assert-Contains $builder 'Test-Path|Get-FileHash' 'A geração deve validar o sidecar SHA-256.'
if ($builder -match 'Set-AuthenticodeSignature|AuthenticodeCertificateThumbprint|build-desktop-setup\.ps1|\.msi') { throw 'O caminho de release não deve assinar nem depender do MSI.' }
 $lifecycleScript = Get-Content -LiteralPath (Join-Path $root 'scripts/tests/verify-installer-data-preservation.ps1') -Raw
Assert-Contains $lifecycleScript "ValidateSet\('Initialize', 'Verify', 'Cleanup'\)" 'Falta um verificador seguro de marcadores sintéticos para VM descartável.'
Assert-Contains $lifecycleScript 'installer-distribution-test' 'O fixture de dados deve ficar limitado a subpastas dedicadas.'
Assert-Contains $lifecycleScript 'Get-FileHash.*SHA256' 'O fixture deve comparar hashes SHA-256 sem expor conteúdos.'
if ($lifecycleScript -match 'VaultStore|vault\.db|masterPassword|Password=|Remove-Item.+PocketVault.{0,20}Recurse') { throw 'O fixture não pode abrir cofres nem remover dados fora das pastas sintéticas dedicadas.' }
Assert-Contains $compilerInstaller 'github\.com/jrsoftware/issrc/releases/download/is-7_1_0/innosetup-7\.1\.0-x64\.exe' 'A CI deve obter uma versão x64 fixa da release oficial verificada.'
Assert-Contains $compilerInstaller 'Get-AuthenticodeSignature' 'A CI deve validar a assinatura do fornecedor do compilador.'
Assert-Contains $compilerInstaller 'Pyrsys B\.V\.' 'A CI deve fixar o publicador esperado do compilador.'
Assert-Contains $compilerInstaller 'WindowStyle Hidden' 'A instalação temporária do compilador não deve abrir uma janela visível.'
Assert-Contains $compilerInstaller 'ISCC\.exe' 'A CI deve confirmar que o compilador está disponível após a preparação.'
if ($compilerInstaller -match '& \$compiler --version\s*\|') { throw 'A verificação do compilador deve capturar o código de saída antes de encaminhar a saída para um pipeline.' }
if ($compilerInstaller -match 'Set-AuthenticodeSignature|New-SelfSignedCertificate') { throw 'Não gerar nem usar certificados de teste para o produto.' }

# Execução real: sem compilador, o gerador tem de falhar cedo, com a mensagem de instalação, sem criar a saída.
$missingTarget = Join-Path ([IO.Path]::GetTempPath()) ('pv-installer-policy-' + [Guid]::NewGuid().ToString('N'))
$missingCompiler = Join-Path ([IO.Path]::GetTempPath()) ('pv-no-iscc-' + [Guid]::NewGuid().ToString('N') + '\ISCC.exe')
$shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$previousErrorPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try { $run = (& $shell -NoProfile -ExecutionPolicy Bypass -File $builderPath -OutputPath $missingTarget -InnoCompilerPath $missingCompiler 2>&1 | Out-String) }
finally { $ErrorActionPreference = $previousErrorPreference }
if ($LASTEXITCODE -eq 0) { throw 'O gerador não pode terminar com sucesso sem o compilador Inno Setup.' }
if ($run -notmatch 'install-inno-setup\.ps1' -or $run -notmatch 'nada foi constru') { throw 'A falta do Inno Setup deve mostrar o passo de instalação para o proprietário.' }
if (Test-Path -LiteralPath $missingTarget) { throw 'A falha por falta do compilador não pode deixar uma pasta de saída.' }

foreach ($page in @('marketing/index.html', 'marketing/en/index.html')) {
    $html = Get-Content -LiteralPath (Join-Path $root $page) -Raw
    # ADR-0092: sem instalador académico publicado, o botão fica inativo e a landing não tem nenhuma ligação ativa
    # para um binário (nem same-origin nem GitHub Releases). Ao publicar, este bloco passa a exigir o destino same-origin.
    Assert-Contains $html '<button[^>]+class="[^"]*download-button[^"]*"[^>]*\bdisabled\b' "O download tem de permanecer inativo em $page até aprovação."
    if ($html -match '(?i)href="[^"]*PocketVaultSetup\.exe|data-download-url=') { throw "A página $page não pode ter uma ligação ativa para o instalador antes da publicação aprovada." }
    if ($html -match 'github\.com/.*/releases') { throw "A página $page não deve encaminhar o utilizador para GitHub Releases." }
}

$csp = Get-Content -LiteralPath (Join-Path $root 'marketing/web.config') -Raw
Assert-Contains $csp "script-src 'self'" 'A CSP deve manter scripts same-origin.'
if ($csp -match 'unsafe-inline|unsafe-eval') { throw 'A CSP não pode permitir unsafe-inline ou unsafe-eval.' }

Write-Host 'Política de distribuição Desktop: verificações passaram.'
