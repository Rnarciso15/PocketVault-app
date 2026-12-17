#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the portable, unsigned distribution zip for PocketVault ClipboardGuard (ADR-0037).

.DESCRIPTION
    Publishes the app self-contained (win-x64) into a temporary folder, drops debug symbols,
    writes a settings template and a LEIA-ME.txt, and zips the result. Unsigned for the same
    reason the Desktop's own portable publish is (ADR-0007): no signing key in CI. It writes
    only under -OutputDirectory and the temp folder; it never touches an installed copy.

.PARAMETER OutputDirectory
    Where the zip is written. Defaults to artifacts\clipboardguard in the repository.
#>
param(
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root

if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts\clipboardguard' }
$stamp = Get-Date -Format 'yyyyMMdd-HHmm'
$commit = (git rev-parse --short HEAD 2>$null)
if (-not $commit) { $commit = 'sem-git' }
$dirty = @(git status --porcelain 2>$null).Count -gt 0
$name = "PocketVaultClipboardGuard-$stamp-$commit"
$staging = Join-Path ([IO.Path]::GetTempPath()) "pv-$name"
$zip = Join-Path $OutputDirectory "$name.zip"

if (Test-Path $staging) { Remove-Item -Recurse -Force $staging }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
if (Test-Path $zip) { Remove-Item -Force $zip }

if ($dirty) {
    Write-Host 'Aviso: ha alteracoes por commitar; o zip leva o que esta no disco, nao o commit.' -ForegroundColor Yellow
}

dotnet publish (Join-Path $root 'src\PocketVault.ClipboardGuard\PocketVault.ClipboardGuard.csproj') `
    --configuration Release --runtime win-x64 --self-contained true --output $staging -m:1 `
    /p:PublishSingleFile=false /p:PublishTrimmed=false /p:PublishReadyToRun=false /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'A publicacao falhou.' }

Get-ChildItem $staging -Recurse -Force -Include *.pdb | Remove-Item -Force

$required = 'PocketVault.ClipboardGuard.exe'
$missing = @($required | Where-Object { -not (Test-Path (Join-Path $staging $_)) })
if ($missing.Count -gt 0) {
    Write-Host ('Falta no pacote: ' + ($missing -join ', ')) -ForegroundColor Red
    exit 1
}

# No settings file at all: LoadOrDefault fails closed to an empty allowlist, and the LEIA-ME
# below is the one place that says how to add the Web site's real origin.
$readme = @"
PocketVault ClipboardGuard - $stamp ($commit$(if ($dirty) { ', com alteracoes por commitar' }))

O QUE E ISTO
Uma app pequena, opcional, que fica na bandeja do sistema e remove a entrada mais recente do
historico do Windows (Win+V) logo a seguir a copiares uma password no PocketVault Web. O Web
continua a funcionar exatamente na mesma sem esta app instalada ou a correr - isto e sempre uma
melhoria, nunca um requisito. Detalhes e limites: docs/decisions/ADR-0037-clipboardguard-app-local.md
no repositorio.

COMO INSTALAR
1. Descompacta este zip para uma pasta a tua escolha (nao precisa de ser a mesma de sempre).
2. Corre PocketVault.ClipboardGuard.exe. Aparece um icone na bandeja do sistema - e assim que sabes
   que esta ativa. "Sair" no menu do icone termina-a.
3. Cria clipboardguard.settings.json ao lado do .exe com a origem (URL) do teu site Web, por
   exemplo:
       { "allowedOrigins": ["https://o-teu-site.exemplo"] }
   Sem este ficheiro (ou sem a tua origem la dentro), a app recusa todos os pedidos - e o
   comportamento seguro por omissao, nao um erro.
4. Volta a abrir a app (ou reinicia-a) depois de criares/editares o ficheiro.

ARRANQUE AUTOMATICO (OPCIONAL)
Esta app nao se regista sozinha para arrancar com o Windows. Se quiseres isso, cria um atalho
para PocketVault.ClipboardGuard.exe na pasta shell:startup (Win+R, escreve shell:startup, Enter).

PORTA
Por omissao usa a porta 51823 em localhost. Para mudar, acrescenta "port" ao mesmo ficheiro de
definicoes:
    { "port": 12345, "allowedOrigins": ["https://o-teu-site.exemplo"] }
"@
[IO.File]::WriteAllText((Join-Path $staging 'LEIA-ME.txt'), $readme, [Text.UTF8Encoding]::new($false))

Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item -Recurse -Force $staging

$hash = (Get-FileHash -Algorithm SHA256 $zip).Hash
$size = [Math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ''
Write-Host "Zip:    $zip" -ForegroundColor Green
Write-Host "Tamanho: $size MB"
Write-Host "SHA-256: $hash"
