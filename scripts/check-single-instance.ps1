<#
.SYNOPSIS
    Verifica que a segunda instância traz a janela escondida de volta à frente.

.DESCRIPTION
    Isto não cabe na suíte de testes: o que se prova é o gestor de janelas do Windows a
    conceder — ou a recusar — o primeiro plano, e isso precisa de dois processos reais.

    O defeito que este guião apanha é traiçoeiro porque parece meio funcionar. Sem a cedência
    de primeiro plano no `SingleInstanceGuard`, a janela **volta a aparecer** mas fica atrás
    das outras e sem foco, e quem está a olhar conclui que a aplicação não abre. Uma
    verificação que só perguntasse "a janela voltou?" passava com o defeito lá dentro. Por
    isso mede-se também quem está em primeiro plano no fim.

    Corre contra a pasta publicada em `bin`, que resolve o seu próprio `data/vault.db` e
    portanto tem um âmbito de mutex diferente de qualquer pen ligada. Não toca em cofres reais
    e não chega a criar nenhum: o ecrã de criação aparece e nunca é respondido.

.EXAMPLE
    dotnet build PocketVault.slnx --configuration Release -m:1
    ./scripts/check-single-instance.ps1
#>
[CmdletBinding()]
param(
    [string] $Executable = (Join-Path $PSScriptRoot '..\src\PocketVault.App\bin\Release\net10.0-windows\PocketVault.App.exe')
)

$ErrorActionPreference = 'Stop'

$exe = (Resolve-Path $Executable).Path

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class NativeWindows {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Auto)]
  public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
'@

# MainWindowHandle só enumera janelas visíveis: zero significa escondida, e é essa a diferença
# que interessa medir aqui.
function Get-Handle($process) { $process.Refresh(); return $process.MainWindowHandle }

function Wait-For([scriptblock] $condition, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

$first = $null
try {
    Write-Host 'A arrancar a primeira instância...'
    $first = Start-Process -FilePath $exe -PassThru
    if (-not (Wait-For { (Get-Handle $first) -ne 0 } 30)) {
        throw 'A primeira instância nunca mostrou janela.'
    }
    $handle = Get-Handle $first
    Write-Host "  pid $($first.Id), janela $handle"

    # WM_CLOSE e não Kill: passa pelo Window.Closing da aplicação, que é o caminho real com que
    # o utilizador esconde a janela para o tabuleiro.
    Write-Host 'A esconder para o tabuleiro...'
    [void][NativeWindows]::SendMessage($handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    if (-not (Wait-For { (Get-Handle $first) -eq 0 } 20)) {
        throw 'A janela não se escondeu; o resto da verificação não provaria nada.'
    }

    Write-Host 'A lançar a segunda instância...'
    $second = Start-Process -FilePath $exe -PassThru
    if (-not $second.WaitForExit(20000)) {
        $second.Kill()
        throw 'A segunda instância não saiu: a guarda de instância única deixou-a abrir.'
    }

    $restored = Wait-For { (Get-Handle $first) -ne 0 } 15
    Start-Sleep -Milliseconds 800
    $foreground = [NativeWindows]::GetForegroundWindow()
    $handle = Get-Handle $first

    $failures = @()
    if ($first.HasExited) { $failures += 'a primeira instância morreu' }
    if (-not $restored)   { $failures += 'a janela não voltou a aparecer' }
    if ($foreground -ne $handle) {
        $failures += "a janela voltou mas ficou atrás (primeiro plano: $foreground, janela: $handle)"
    }

    if ($failures.Count -gt 0) {
        Write-Host ''
        Write-Host 'FALHOU:' -ForegroundColor Red
        $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
        exit 1
    }

    Write-Host ''
    Write-Host "PASSOU: a janela voltou ($handle) e ficou em primeiro plano." -ForegroundColor Green
}
finally {
    if ($first -and -not $first.HasExited) {
        $first.Kill()
        [void]$first.WaitForExit(5000)
    }
}
