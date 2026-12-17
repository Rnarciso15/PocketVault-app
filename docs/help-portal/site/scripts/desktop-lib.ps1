# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
# Ferramentas para gravar o PocketVault Desktop REAL (WPF) com a Automatização da Interface do Windows (UIA).
# Arranca a app com um perfil de teste descartável (POCKETVAULT_TEST_PROFILE_ROOT), nunca o %LOCALAPPDATA%\PocketVault de ninguém.
# Só dados fictícios. Não publica nada nem fala com serviços externos.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PvWin {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
$UIA = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]

function Start-PvDesktop([string] $Exe, [string] $ProfileRoot = '') {
  $guid = [guid]::NewGuid().ToString('N')
  $script:ProfileRoot = if ($ProfileRoot) { $ProfileRoot } else { Join-Path ([IO.Path]::GetTempPath()) "PocketVault-TestProfiles\$guid" }
  New-Item -ItemType Directory -Force $script:ProfileRoot | Out-Null
  $env:POCKETVAULT_TEST_PROFILE_ROOT = $script:ProfileRoot
  $script:Proc = Start-Process $Exe -PassThru
  for ($i = 0; $i -lt 60 -and $script:Proc.MainWindowHandle -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 500; $script:Proc.Refresh() }
  $script:Hwnd = $script:Proc.MainWindowHandle
  [PvWin]::MoveWindow($script:Hwnd, 80, 40, 1180, 760, $true) | Out-Null
  [PvWin]::SetForegroundWindow($script:Hwnd) | Out-Null
  Start-Sleep -Seconds 2
}
function Stop-PvDesktop { if ($script:Proc -and -not $script:Proc.HasExited) { $script:Proc.CloseMainWindow() | Out-Null; Start-Sleep 1; if (-not $script:Proc.HasExited) { $script:Proc.Kill() } } }
function Get-PvRoot { $UIA::FromHandle($script:Hwnd) }
function Find-Pv([string] $Id = '', [string] $Name = '', [int] $Index = 0, [int] $Timeout = 8) {
  $end = (Get-Date).AddSeconds($Timeout)
  do {
    $matches = @(foreach ($e in (Get-PvRoot).FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      $c = $e.Current
      if (($Id -eq '' -or $c.AutomationId -eq $Id) -and ($Name -eq '' -or $c.Name -like $Name) -and -not $c.IsOffscreen) { $e }
    })
    if ($matches.Count -gt $Index) { return $matches[$Index] }
    Start-Sleep -Milliseconds 300
  } while ((Get-Date) -lt $end)
  throw "Elemento não encontrado: id='$Id' nome='$Name'"
}
function Invoke-Pv($Element) {
  $pattern = $null
  if ($Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $pattern)) { $pattern.Invoke(); return }
  if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $pattern)) { $pattern.Select(); return }
  if ($Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref] $pattern)) { $pattern.Toggle(); return }
  $r = $Element.Current.BoundingRectangle
  [System.Windows.Forms.Cursor]::Position = [System.Drawing.Point]::new([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
  Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);' -Name Mouse -Namespace Pv -ErrorAction SilentlyContinue
  [Pv.Mouse]::mouse_event(2, 0, 0, 0, 0); [Pv.Mouse]::mouse_event(4, 0, 0, 0, 0)
}
function Click-Pv([string] $Id = '', [string] $Name = '', [int] $Index = 0) { Invoke-Pv (Find-Pv -Id $Id -Name $Name -Index $Index); Start-Sleep -Milliseconds 700 }
function Type-Pv($Element, [string] $Text) {
  [PvWin]::SetForegroundWindow($script:Hwnd) | Out-Null
  try { $Element.SetFocus() } catch { Invoke-Pv $Element }; Start-Sleep -Milliseconds 250
  [System.Windows.Forms.SendKeys]::SendWait(($Text -replace '([+^%~(){}\[\]])', '{$1}'))
  Start-Sleep -Milliseconds 300
}
function Save-PvShot([string] $Path) {
  $rect = New-Object PvWin+RECT; [PvWin]::GetWindowRect($script:Hwnd, [ref] $rect) | Out-Null
  $w = $rect.Right - $rect.Left; $h = $rect.Bottom - $rect.Top
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
  [PvWin]::PrintWindow($script:Hwnd, $hdc, 2) | Out-Null
  $g.ReleaseHdc($hdc); $g.Dispose()
  $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
function Dump-Pv([int] $Max = 120) {
  $n = 0
  foreach ($e in (Get-PvRoot).FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    $c = $e.Current
    if (($c.Name -or $c.AutomationId) -and -not $c.IsOffscreen) { '{0}|{1}|{2}' -f $c.ControlType.ProgrammaticName.Replace('ControlType.', ''), $c.AutomationId, $c.Name; if (++$n -ge $Max) { break } }
  }
}
function Paste-Pv($Element, [string] $Text) {
  [PvWin]::SetForegroundWindow($script:Hwnd) | Out-Null
  try { $Element.SetFocus() } catch { Invoke-Pv $Element }
  Start-Sleep -Milliseconds 250
  [System.Windows.Forms.Clipboard]::SetText($Text)
  [System.Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep -Milliseconds 400
  [System.Windows.Forms.Clipboard]::Clear()
}
function Save-PvScreen([string] $Path) {
  $rect = New-Object PvWin+RECT; [PvWin]::GetWindowRect($script:Hwnd, [ref] $rect) | Out-Null
  $w = $rect.Right - $rect.Left; $h = $rect.Bottom - $rect.Top
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bmp.Size); $g.Dispose()
  $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

# ---- Gravação REAL do ecrã (ffmpeg gdigrab): cursor visível, cortes de esperas, legendas e desfoque de zonas sensíveis ----
Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p);' -Name Mouse2 -Namespace Pv -UsingNamespace System.Drawing -ReferencedAssemblies System.Drawing -ErrorAction SilentlyContinue
function Set-PvWindow([int] $W = 1600, [int] $H = 900, [int] $X = -1, [int] $Y = -1) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  if ($X -lt 0) { $X = [int](($b.Width - $W) / 2) }
  if ($Y -lt 0) { $Y = [int](($b.Height - $H) / 2) }
  [PvWin]::MoveWindow($script:Hwnd, $X, $Y, $W, $H, $true) | Out-Null; Start-Sleep -Milliseconds 800
}
function Get-PvRegion { $r = (Get-PvRoot).Current.BoundingRectangle; @{ X = [int]$r.X; Y = [int]$r.Y; W = ([int]$r.Width) -band -2; H = ([int]$r.Height) -band -2 } }
function Start-PvRecording([string] $OutDir, [string] $Name) {
  New-Item -ItemType Directory -Force $OutDir | Out-Null
  $script:RecRegion = Get-PvRegion; $script:RecRaw = Join-Path $OutDir "$Name.raw.mp4"; $script:RecName = $Name; $script:RecOut = $OutDir
  $script:Cues = @(); $script:Cuts = @(); $script:Blurs = @(); $script:CutStart = $null
  $ffArgs = "-y -loglevel error -f gdigrab -framerate 30 -draw_mouse 1 -offset_x $($script:RecRegion.X) -offset_y $($script:RecRegion.Y) -video_size $($script:RecRegion.W)x$($script:RecRegion.H) -i desktop -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p `"$($script:RecRaw)`""
  $psi = New-Object System.Diagnostics.ProcessStartInfo 'ffmpeg', $ffArgs; $psi.RedirectStandardInput = $true; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
  $script:Ff = [System.Diagnostics.Process]::Start($psi)
  for ($i = 0; $i -lt 40 -and -not (Test-Path $script:RecRaw); $i++) { Start-Sleep -Milliseconds 100 }
  Start-Sleep -Milliseconds 400; $script:T0 = Get-Date
}
function Get-PvT { ((Get-Date) - $script:T0).TotalSeconds }
function Add-PvCue([string] $Pt, [string] $En) { $script:Cues += [pscustomobject]@{ t = [math]::Round((Get-PvT), 2); pt = $Pt; en = $En } }
function Start-PvCut { $script:CutStart = Get-PvT }
function Stop-PvCut { if ($null -ne $script:CutStart) { $script:Cuts += ,@([math]::Round($script:CutStart, 2), [math]::Round((Get-PvT), 2)); $script:CutStart = $null } }
# Desfoca (em tempo de edição) a zona de um elemento enquanto durar o bloco; as coordenadas são relativas à região gravada.
function Add-PvBlur($Element, [double] $From, [double] $To) {
  $r = $Element.Current.BoundingRectangle
  $script:Blurs += [pscustomobject]@{ from = [math]::Round($From, 2); to = [math]::Round($To, 2); x = [int]($r.X - $script:RecRegion.X); y = [int]($r.Y - $script:RecRegion.Y); w = [int]$r.Width; h = [int]$r.Height }
}
function Stop-PvRecording {
  if (-not $script:Ff) { return }
  Stop-PvCut
  Start-Sleep -Milliseconds 700
  $script:Ff.StandardInput.WriteLine('q'); $null = $script:Ff.WaitForExit(8000); if (-not $script:Ff.HasExited) { $script:Ff.Kill() }
  $meta = @{ name = $script:RecName; duration = [math]::Round((Get-PvT), 2); region = $script:RecRegion; cues = $script:Cues; cuts = $script:Cuts; blurs = $script:Blurs }
  $meta | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 (Join-Path $script:RecOut "$($script:RecName).timeline.json")
}
function Move-PvMouse([int] $X, [int] $Y, [int] $Steps = 18) {
  $p = New-Object System.Drawing.Point; [Pv.Mouse2]::GetCursorPos([ref] $p) | Out-Null
  for ($i = 1; $i -le $Steps; $i++) { $t = $i / $Steps; $e = $t * $t * (3 - 2 * $t); [Pv.Mouse2]::SetCursorPos([int]($p.X + ($X - $p.X) * $e), [int]($p.Y + ($Y - $p.Y) * $e)) | Out-Null; Start-Sleep -Milliseconds 14 }
}
# Clique real: move o cursor (visível na gravação) e carrega; cai para UIA se o elemento não tiver posição.
function Real-Click($Element) {
  $r = $Element.Current.BoundingRectangle
  if ($r.Width -le 0) { Invoke-Pv $Element; return }
  Move-PvMouse ([int]($r.X + $r.Width / 2)) ([int]($r.Y + $r.Height / 2)); Start-Sleep -Milliseconds 250
  [Pv.Mouse2]::mouse_event(2, 0, 0, 0, 0); Start-Sleep -Milliseconds 70; [Pv.Mouse2]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds 700
}
function RClick([string] $Id = '', [string] $Name = '', [int] $Index = 0) { Real-Click (Find-Pv -Id $Id -Name $Name -Index $Index) }
function Type-Human($Element, [string] $Text, [int] $DelayMs = 55) {
  Real-Click $Element
  foreach ($ch in $Text.ToCharArray()) { $s = [string]$ch; if ('+^%~(){}[]'.Contains($s)) { $s = "{$s}" }; [System.Windows.Forms.SendKeys]::SendWait($s); Start-Sleep -Milliseconds $DelayMs }
  Start-Sleep -Milliseconds 300
}
