# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
# Grava imagens REAIS do PocketVault Desktop (WPF) para a Ajuda, com um perfil de teste descartável e dados fictícios.
# Uso: powershell -File capture-desktop-media.ps1 -Exe <PocketVault.App.exe> -Out <pasta de saída>
# Não toca em %LOCALAPPDATA%\PocketVault (usa POCKETVAULT_TEST_PROFILE_ROOT) nem acede à rede.
param([Parameter(Mandatory)][string] $Exe, [Parameter(Mandatory)][string] $Out)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'desktop-lib.ps1')
New-Item -ItemType Directory -Force $Out | Out-Null
$Master = 'Principal-demo-ficticia-1!'
$Csv = Join-Path $Out 'passwords-exemplo.csv'
@'
name,url,username,password,note
Biblioteca Municipal (exemplo),https://biblioteca.example.invalid,leitor.exemplo@example.invalid,Livros-Exemplo-2026!,Conta fictícia
Clube de Xadrez (exemplo),https://xadrez.example.invalid,jogador.exemplo@example.invalid,Torre-Exemplo-2026!,Conta fictícia
Ginásio (exemplo),https://ginasio.example.invalid,atleta.exemplo@example.invalid,Treino-Exemplo-2026!,Conta fictícia
'@ | Set-Content -Encoding UTF8 $Csv

function Snap([string] $Name) { Start-Sleep -Milliseconds 500; Save-PvShot (Join-Path $Out "$Name.png"); "ok $Name" }
function Try-Step([string] $Name, [scriptblock] $Body) { try { & $Body } catch { "FALHOU $Name : $($_.Exception.Message)" } }
function Fill-Entry([string] $Name, [string] $User, [string] $Password, [string] $Site) {
  Type-Pv (Find-Pv -Id 'NameBox') $Name
  Type-Pv (Find-Pv -Name 'Utilizador ou e-mail' -Index 0) $User
  Type-Pv (Find-Pv -Id 'SecretBox' -Index 0) $Password
  Type-Pv (Find-Pv -Name 'Website' -Index 0) $Site
}

Start-PvDesktop $Exe
try {
  # 1. Criar o cofre
  Try-Step 'criar' {
    Click-Pv -Name 'Agora n*o'
    Type-Pv (Find-Pv -Id 'SecretBox' -Index 0) $Master
    Type-Pv (Find-Pv -Id 'SecretBox' -Index 1) $Master
    Snap 'desktop-01-criar-cofre'
    Click-Pv -Id 'Submit'; Start-Sleep 5
    Snap 'desktop-02-kit-recuperacao'
    Click-Pv -Name 'OK'; Start-Sleep 2
    Snap 'desktop-03-primeiros-passos'
    Click-Pv -Id 'OnboardingSkip'; Start-Sleep 1
    Snap 'desktop-04-passwords-vazio'
  }
  # 2. Credencial
  Try-Step 'credencial' {
    Click-Pv -Name 'Nova password' -Index 0; Start-Sleep 3
    Snap 'desktop-05-nova-password-vazia'
    Fill-Entry 'Biblioteca Municipal (exemplo)' 'leitor.exemplo@example.invalid' 'Livros-Exemplo-2026!' 'https://biblioteca.example.invalid'
    Snap 'desktop-06-nova-password-preenchida'
    Click-Pv -Name 'Guardar'; Start-Sleep 2
    Snap 'desktop-07-passwords-lista'
  }
  # 3. Gerador
  Try-Step 'gerador' { Click-Pv -Name 'Gerador' -Index 0; Start-Sleep 2; Snap 'desktop-08-gerador' }
  # 4. Notas
  Try-Step 'notas' {
    Click-Pv -Name 'Notas' -Index 0; Start-Sleep 2
    Snap 'desktop-09-notas-vazio'
    Click-Pv -Name 'Nova nota' -Index 0; Start-Sleep 3
    Type-Pv (Find-Pv -Id 'TitleBox') 'Lista de tarefas (exemplo)'
    Paste-Pv (Find-Pv -Id 'Editor') 'Renovar o cartão da biblioteca. Rever as passwords antigas.'
    Snap 'desktop-10-nota-editor'
    Click-Pv -Name 'Guardar a nota'; Start-Sleep 2
    Snap 'desktop-11-nota-guardada'
  }
  # 5. Documentos
  Try-Step 'documentos' { Click-Pv -Name 'Documentos' -Index 0; Start-Sleep 2; Snap 'desktop-12-documentos' }
  # 6. Importar CSV (diálogo nativo do Windows)
  Try-Step 'importar' {
    Click-Pv -Name 'Importar' -Index 0; Start-Sleep 2
    Snap 'desktop-13-importar-origem'
    Click-Pv -Id 'GoogleSource'; Click-Pv -Id 'ContinueButton'; Start-Sleep 2
    Snap 'desktop-14-importar-ficheiro'
    Click-Pv -Id 'ChooseFileButton'; Start-Sleep 2
    [System.Windows.Forms.SendKeys]::SendWait(($Csv -replace '([+^%~(){}\[\]])', '{$1}')); Start-Sleep 1
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 3
    Snap 'desktop-15-importar-confirmar'
    Click-Pv -Id 'ContinueButton'; Start-Sleep 3
    Snap 'desktop-16-importar-resultado'
  }
  # 7. Backups
  Try-Step 'backups' {
    Click-Pv -Name 'Backups' -Index 0; Start-Sleep 2
    Snap 'desktop-17-backups-vazio'
    Click-Pv -Id 'CreateButton'; Start-Sleep 4
    Snap 'desktop-18-backups-criado'
  }
  # 8. Definições e Segurança
  Try-Step 'definicoes' { Click-Pv -Name 'Defini*' -Index 0; Start-Sleep 2; Snap 'desktop-19-definicoes-geral' }
  Try-Step 'seguranca' {
    Click-Pv -Name 'Seguran*' -Index 0; Start-Sleep 2; Snap 'desktop-20-seguranca'
    Click-Pv -Id 'EnableTotpButton'; Start-Sleep 3; Start-Sleep 1; Save-PvScreen (Join-Path $Out 'desktop-21-autenticador.png')
  }
  Try-Step 'sobre' { Click-Pv -Id 'AboutTab'; Start-Sleep 2; Snap 'desktop-22-sobre' }
} finally { Stop-PvDesktop; Remove-Item $Csv -ErrorAction SilentlyContinue }
