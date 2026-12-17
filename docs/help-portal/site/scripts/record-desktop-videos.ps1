# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
# Grava VIDEOS REAIS do PocketVault Desktop (gdigrab da janela, cursor real) para a Ajuda, com perfil descartável e dados fictícios.
# Uso: powershell -NoProfile -ExecutionPolicy Bypass -File record-desktop-videos.ps1 -Exe <PocketVault.App.exe> -Out <pasta> [-Only atalhos,atualizacoes,avaliacao-suporte,kit]
# Depois: FFMPEG_PATH=ffmpeg node encode-desktop-recording.mjs <Out> <saída> [nomes]
# NÃO testado até à primeira sessão interativa autorizada; ajustar ids com Dump-Pv se necessário. Guardar com BOM UTF-8 (PowerShell 5).
param([Parameter(Mandatory)][string] $Exe, [Parameter(Mandatory)][string] $Out, [string[]] $Only = @('atalhos', 'atualizacoes', 'avaliacao-suporte', 'kit'))
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'desktop-lib.ps1')
$Master = 'Principal-demo-ficticia-1!'   # password fictícia, só para o perfil descartável
function Cue([string] $Pt, [string] $En, [double] $Wait = 3.5) { Add-PvCue $Pt $En; Start-Sleep -Milliseconds ([int]($Wait * 1000)) }
function Prepare-Vault {
  Click-Pv -Name 'Agora n*o'
  Type-Pv (Find-Pv -Id 'SecretBox' -Index 0) $Master
  Type-Pv (Find-Pv -Id 'SecretBox' -Index 1) $Master
  Click-Pv -Id 'Submit'; Start-Sleep 5
  Click-Pv -Name 'OK'; Start-Sleep 2
  Click-Pv -Id 'OnboardingSkip'; Start-Sleep 1
}
function Open-Settings { Real-Click (Find-Pv -Name 'Defini*' -Index 0); Start-Sleep 2 }

# Um perfil descartável novo por clip (nunca %LOCALAPPDATA%\PocketVault).
function Run-Clip([string] $Name, [scriptblock] $Body, [switch] $NoVault) {
  if ($Only -notcontains ($Name -replace '^app-', '')) { return }
  Start-PvDesktop $Exe
  try {
    Set-PvWindow 1600 900
    if (-not $NoVault) { Start-PvCut; Prepare-Vault; Stop-PvCut }   # preparação cortada: o vídeo começa já no cofre
    Start-PvRecording $Out $Name; & $Body; Stop-PvRecording
  } finally { Stop-PvDesktop }
}
# Nota: Start-PvCut antes de Start-PvRecording só faz sentido com gravação ativa; se falhar, gravar a preparação fora (ver README do cenário).

Run-Clip 'atalhos' {
  Cue 'Em «Definições» → «Geral» está a lista de atalhos de teclado.' 'Under “Settings” → “General” is the keyboard shortcut list.'
  Open-Settings; Real-Click (Find-Pv -Id 'GeneralTab'); Start-Sleep 1
  Cue 'Percorre a lista: cada atalho mostra a combinação e o que faz.' 'Scroll the list: each shortcut shows the key combination and what it does.' 4
  Move-PvMouse 1100 600; [System.Windows.Forms.SendKeys]::SendWait('{PGDN}'); Start-Sleep 2
}
Run-Clip 'atualizacoes' {
  Cue 'Quando há uma versão nova, aparece o botão «Atualizar» no topo.' 'When a new version exists, the “Update” button appears at the top.'
  Real-Click (Find-Pv -Id 'UpdateAction'); Start-Sleep 2
  Cue 'Escolhes «Atualizar agora» ou «Atualizar mais tarde»; nada se instala sem a tua ação.' 'Choose “Update now” or “Update later”; nothing installs without your action.' 4
}
Run-Clip 'avaliacao-suporte' {
  Open-Settings; Real-Click (Find-Pv -Id 'AboutTab'); Start-Sleep 1
  Cue 'Em «Sobre» encontras «Avaliar o PocketVault» e o apoio ao projeto.' 'Under “About” you find “Rate PocketVault” and project support.'
  Cue 'O formulário abre no browser; não partilhes passwords nem códigos.' 'The form opens in your browser; do not share passwords or codes.' 4
}
# O kit de recuperação precisa do código do passo 1 (obtido via «Guardar num ficheiro», lido e apagado) e termina com «Concluir».
# Fluxo: criar cofre → diálogo nativo da chave → tutorial → camada do kit (CurrentPassword → GenerateButton → ConfirmationCodeInput + ConfirmPassword + caixa → Concluir). Desfocar o código com Add-PvBlur.
