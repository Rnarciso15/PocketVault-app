[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $AppPath,
    [ValidateRange(30, 900)][int] $UiTimeoutSeconds = 180,
    [switch] $ManualTrayExit
)

$ErrorActionPreference = 'Stop'
$AppPath = (Resolve-Path -LiteralPath $AppPath).Path
$manualProcessLeftRunning = $false
$manualReopenedAndLocked = $false
if ($ManualTrayExit) {
    $profilesParent = Join-Path ([IO.Path]::GetTempPath()) 'PocketVault-TestProfiles'
    if (Test-Path -LiteralPath $profilesParent -PathType Container) {
        if (([IO.File]::GetAttributes($profilesParent) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Manual tray validation refuses a reparse point at the synthetic-profile parent.'
        }
    } else {
        $null = New-Item -ItemType Directory -Path $profilesParent
    }
    $profileRoot = Join-Path $profilesParent ([guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $profileRoot
} else {
    $profileRoot = $env:POCKETVAULT_TEST_PROFILE_ROOT
}
if ([string]::IsNullOrWhiteSpace($profileRoot) -or -not (Test-Path -LiteralPath $profileRoot -PathType Container)) {
    throw 'WPF UI automation requires the disposable test profile created by the harness.'
}
if (-not [Environment]::UserInteractive) { throw 'WPF UI automation requires an interactive Windows desktop session.' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class PocketVaultTrayInterop
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NotifyIconIdentifier
    {
        public uint Size;
        public IntPtr WindowHandle;
        public uint Id;
        public Guid Guid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IconRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public delegate bool EnumThreadWindowsCallback(IntPtr windowHandle, IntPtr state);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EnumThreadWindows(uint threadId, EnumThreadWindowsCallback callback, IntPtr state);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetClassName(IntPtr windowHandle, StringBuilder className, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr windowHandle, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("shell32.dll", PreserveSig = true)]
    public static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out IconRectangle rectangle);
}
'@
$started = $null
$startedUtc = $null
$script:lastTrayUiaHResult = $null
$script:lastAutomationHResult = $null

function Find-Element([string] $Name, [System.Windows.Automation.ControlType] $ControlType, [int] $ProcessId = $started.Id) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ControlType))
    try {
        $element = $automation.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        $script:lastAutomationHResult = $null
        return $element
    } catch [Runtime.InteropServices.COMException] {
        # The desktop UIA provider can transiently return E_UNEXPECTED while WPF
        # creates/destroys modal windows. Wait-Element retries until its deadline.
        $script:lastAutomationHResult = '0x{0:X8}' -f $_.Exception.HResult
        return $null
    }
}

function Wait-Element([string] $Name, [System.Windows.Automation.ControlType] $ControlType, [int] $TimeoutSeconds = $UiTimeoutSeconds) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($started.HasExited) { throw 'PocketVault exited before the expected WPF control appeared.' }
        $element = Find-Element $Name $ControlType
        if ($element) { return $element }
        if ($Name -eq 'Passwords' -and (Find-Element 'Ocorreu um erro inesperado ao desbloquear. O cofre continua bloqueado; tenta novamente.' ([System.Windows.Automation.ControlType]::Text))) {
            throw 'WPF create/unlock reached the app generic failure feedback; the vault remained locked.'
        }
        if ($Name -eq 'Chave de recuperação' -and (Find-Element 'A confirmação não coincide.' ([System.Windows.Automation.ControlType]::Text))) {
            throw 'WPF UI automation could not submit matching synthetic password fields.'
        }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    if ($script:lastAutomationHResult) {
        throw "Timed out waiting for WPF control '$Name'; UI Automation last returned $script:lastAutomationHResult."
    }
    throw "Timed out waiting for WPF control '$Name'."
}

function Click-Element([string] $Name) {
    $element = Wait-Element $Name ([System.Windows.Automation.ControlType]::Button)
    if ($element.Current.IsOffscreen -or -not $element.Current.IsEnabled) {
        throw "WPF control '$Name' is not visible and enabled."
    }
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Activate-App {
    $shell = New-Object -ComObject WScript.Shell
    if (-not $shell.AppActivate($started.Id)) {
        throw 'Windows could not activate the synthetic PocketVault process for keyboard input.'
    }
}

function Find-OptionalButton([string] $Name) {
    return Find-Element $Name ([System.Windows.Automation.ControlType]::Button)
}

function Assert-SyntheticVaultResourcesReleased {
    $dataDirectory = Join-Path $profileRoot 'data'
    $databasePath = Join-Path $dataDirectory 'vault.db'
    if (-not (Test-Path -LiteralPath $databasePath -PathType Leaf)) {
        throw 'The synthetic vault database is missing after graceful shutdown.'
    }
    foreach ($fileName in @('vault.db', 'vault.db-wal', 'vault.db-shm', 'vault.db-journal')) {
        $candidate = Join-Path $dataDirectory $fileName
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $resourceCheck = [IO.File]::Open(
                $candidate,
                [IO.FileMode]::Open,
                [IO.FileAccess]::ReadWrite,
                [IO.FileShare]::None)
            $resourceCheck.Dispose()
        }
    }
    Write-Output 'WPF lifecycle: synthetic SQLite database and present sidecars opened exclusively after graceful exit.'
}

function Assert-SyntheticProcessIdentity {
    if ($started.HasExited) { throw 'The synthetic PocketVault process exited before the tray action.' }
    $started.Refresh()
    if ($started.StartTime.ToUniversalTime() -ne $startedUtc) {
        throw 'PocketVault process identity changed; refusing to act on the tray.'
    }
    $runningPath = [IO.Path]::GetFullPath($started.MainModule.FileName)
    if (-not [string]::Equals($runningPath, $AppPath, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The running executable does not match the synthetic PocketVault target.'
    }
}

function Get-PocketVaultTrayRegistration {
    Assert-SyntheticProcessIdentity
    $registrations = [System.Collections.Generic.List[object]]::new()
    $callback = [PocketVaultTrayInterop+EnumThreadWindowsCallback]{
        param($windowHandle, $state)
        $ownerProcessId = [uint32]0
        [void][PocketVaultTrayInterop]::GetWindowThreadProcessId($windowHandle, [ref]$ownerProcessId)
        if ($ownerProcessId -ne $started.Id) { return $true }

        $className = [Text.StringBuilder]::new(256)
        [void][PocketVaultTrayInterop]::GetClassName($windowHandle, $className, $className.Capacity)
        if (-not $className.ToString().StartsWith('WindowsForms10.Window.', [StringComparison]::Ordinal)) { return $true }

        for ($iconId = 0; $iconId -le 255; $iconId++) {
            $identifier = [PocketVaultTrayInterop+NotifyIconIdentifier]::new()
            $identifier.Size = [uint32][Runtime.InteropServices.Marshal]::SizeOf([type][PocketVaultTrayInterop+NotifyIconIdentifier])
            $identifier.WindowHandle = $windowHandle
            $identifier.Id = [uint32]$iconId
            $rectangle = [PocketVaultTrayInterop+IconRectangle]::new()
            $result = [PocketVaultTrayInterop]::Shell_NotifyIconGetRect([ref]$identifier, [ref]$rectangle)
            if ($result -eq 0) {
                $registrations.Add([pscustomobject]@{ WindowHandle = $windowHandle; Id = $iconId; Rectangle = $rectangle })
            }
        }
        return $true
    }

    foreach ($thread in $started.Threads) {
        [void][PocketVaultTrayInterop]::EnumThreadWindows([uint32]$thread.Id, $callback, [IntPtr]::Zero)
    }
    return $registrations
}

function Get-CurrentTrayRectangle($Registration) {
    Assert-SyntheticProcessIdentity
    $identifier = [PocketVaultTrayInterop+NotifyIconIdentifier]::new()
    $identifier.Size = [uint32][Runtime.InteropServices.Marshal]::SizeOf([type][PocketVaultTrayInterop+NotifyIconIdentifier])
    $identifier.WindowHandle = $Registration.WindowHandle
    $identifier.Id = [uint32]$Registration.Id
    $rectangle = [PocketVaultTrayInterop+IconRectangle]::new()
    $result = [PocketVaultTrayInterop]::Shell_NotifyIconGetRect([ref]$identifier, [ref]$rectangle)
    if ($result -ne 0) { throw 'Windows could not resolve the registered PocketVault tray icon rectangle.' }
    return $rectangle
}

function Test-SameRectangle($Left, $Right) {
    return $Left.Left -eq $Right.Left -and $Left.Top -eq $Right.Top -and
        $Left.Right -eq $Right.Right -and $Left.Bottom -eq $Right.Bottom
}

function Get-VisiblePocketVaultWindows {
    Assert-SyntheticProcessIdentity
    $windows = [System.Collections.Generic.List[object]]::new()
    $callback = [PocketVaultTrayInterop+EnumThreadWindowsCallback]{
        param($windowHandle, $state)
        $ownerProcessId = [uint32]0
        [void][PocketVaultTrayInterop]::GetWindowThreadProcessId($windowHandle, [ref]$ownerProcessId)
        if ($ownerProcessId -ne $started.Id) { return $true }
        $className = [Text.StringBuilder]::new(256)
        [void][PocketVaultTrayInterop]::GetClassName($windowHandle, $className, $className.Capacity)
        $windows.Add([pscustomobject]@{
            Handle = $windowHandle
            ClassName = $className.ToString()
            IsVisible = [PocketVaultTrayInterop]::IsWindowVisible($windowHandle)
        })
        return $true
    }
    foreach ($thread in $started.Threads) {
        [void][PocketVaultTrayInterop]::EnumThreadWindows([uint32]$thread.Id, $callback, [IntPtr]::Zero)
    }
    return $windows
}

function Find-OverflowButtonForRectangle($Rectangle) {
    $taskbar = [PocketVaultTrayInterop]::FindWindow('Shell_TrayWnd', $null)
    if ($taskbar -eq [IntPtr]::Zero) { throw 'Windows taskbar window is unavailable.' }
    $shellProcessId = [uint32]0
    [void][PocketVaultTrayInterop]::GetWindowThreadProcessId($taskbar, [ref]$shellProcessId)
    if ($shellProcessId -eq 0) { throw 'Could not verify the Windows taskbar process.' }

    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$shellProcessId),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))
    $buttons = $automation.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
    $matches = [System.Collections.Generic.List[System.Windows.Automation.AutomationElement]]::new()
    foreach ($button in $buttons) {
        $current = $button.Current
        if ($current.AutomationId -ne 'SystemTrayIcon' -or $current.ClassName -ne 'SystemTray.NormalButton') { continue }
        $bounds = $current.BoundingRectangle
        if ($bounds.X -eq $Rectangle.Left -and $bounds.Y -eq $Rectangle.Top -and
            $bounds.Width -eq ($Rectangle.Right - $Rectangle.Left) -and
            $bounds.Height -eq ($Rectangle.Bottom - $Rectangle.Top)) {
            $matches.Add($button)
        }
    }
    if ($matches.Count -gt 1) { throw 'The shell reports multiple overflow buttons at the synthetic icon location.' }
    if ($matches.Count -eq 1) { return $matches[0] }
    return $null
}

function Reveal-PocketVaultTrayIcon($Registration) {
    $before = Get-CurrentTrayRectangle $Registration
    $overflowButton = Find-OverflowButtonForRectangle $before
    if (-not $overflowButton) { return $before }
    if (-not $overflowButton.Current.IsEnabled -or $overflowButton.Current.IsOffscreen) {
        throw 'The identified Windows hidden-icons button is unavailable.'
    }

    # The HWND/uID pair belongs to the synthetic process and its rectangle exactly
    # matches the shell chevron. Invoke only that identified system-tray overflow button.
    $overflowButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        Assert-SyntheticProcessIdentity
        $current = Get-CurrentTrayRectangle $Registration
        if (-not (Test-SameRectangle $before $current)) {
            if (Find-OverflowButtonForRectangle $current) {
                throw 'The PocketVault icon still resolves to the hidden-icons button after opening the overflow.'
            }
            return $current
        }
        Start-Sleep -Milliseconds 100
    } while ($deadline.Elapsed.TotalSeconds -lt 5)
    throw 'Opening the Windows hidden-icons overflow did not reveal the synthetic PocketVault icon.'
}

function Find-VisibleTrayExitMenuItem {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, 'Sair'),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))
    $visible = [System.Collections.Generic.List[System.Windows.Automation.AutomationElement]]::new()
    foreach ($window in (Get-VisiblePocketVaultWindows)) {
        if (-not $window.IsVisible -or -not $window.ClassName.StartsWith('WindowsForms10.Window.', [StringComparison]::Ordinal)) { continue }
        try {
            $popup = [System.Windows.Automation.AutomationElement]::FromHandle($window.Handle)
            $items = $popup.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
            foreach ($item in $items) {
                $current = $item.Current
                if ($current.ProcessId -eq $started.Id -and -not $current.IsOffscreen -and $current.IsEnabled) {
                    $visible.Add($item)
                }
            }
        } catch [Runtime.InteropServices.COMException] {
            $script:lastTrayUiaHResult = '0x{0:X8}' -f $_.Exception.HResult
        }
    }
    if ($visible.Count -gt 1) { throw 'Multiple visible Sair menu items belong to the synthetic PocketVault process.' }
    if ($visible.Count -eq 1) {
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $ancestor = $walker.GetParent($visible[0])
        $menuFound = $false
        for ($depth = 0; $depth -lt 8 -and $ancestor; $depth++) {
            $current = $ancestor.Current
            if ($current.ControlType -eq [System.Windows.Automation.ControlType]::Menu -and
                $current.ProcessId -eq $started.Id -and -not $current.IsOffscreen) {
                $menuFound = $true
                break
            }
            $ancestor = $walker.GetParent($ancestor)
        }
        if (-not $menuFound) { throw 'The visible Sair item is not inside a menu owned by the synthetic PocketVault process.' }
        return $visible[0]
    }
    return $null
}

function Exit-ThroughRealTrayMenu {
    Assert-SyntheticProcessIdentity
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    $registrations = $null
    do {
        $registrations = Get-PocketVaultTrayRegistration
        if ($registrations.Count -gt 1) { throw 'Multiple notification icons belong to the synthetic PocketVault process.' }
        if ($registrations.Count -eq 1) { break }
        Start-Sleep -Milliseconds 100
    } while ($deadline.Elapsed.TotalSeconds -lt 5)
    if (-not $registrations -or $registrations.Count -ne 1) {
        throw 'The shell did not expose exactly one notification icon registered by the synthetic PocketVault process.'
    }

    $iconRectangle = Reveal-PocketVaultTrayIcon $registrations[0]
    $clickX = [int](($iconRectangle.Left + $iconRectangle.Right) / 2)
    $clickY = [int](($iconRectangle.Top + $iconRectangle.Bottom) / 2)
    Assert-SyntheticProcessIdentity
    if (-not [PocketVaultTrayInterop]::SetCursorPos($clickX, $clickY)) {
        throw 'Windows could not position the pointer at the shell-reported synthetic PocketVault icon.'
    }

    # WinForms receives the documented tray callback message and WM_RBUTTONUP to
    # open its actual production ContextMenuStrip. The HWND/uID is resolved from
    # the synthetic process and verified immediately before dispatch; ExitApplication
    # itself is never called by this runner.
    $callbackField = [System.Windows.Forms.NotifyIcon].GetField(
        'WM_TRAYMOUSEMESSAGE', [Reflection.BindingFlags]'Static,NonPublic')
    if (-not $callbackField -or -not $callbackField.IsLiteral) {
        throw 'The active WinForms runtime does not expose its NotifyIcon callback contract; refusing a guessed message.'
    }
    $callbackMessage = [uint32]$callbackField.GetRawConstantValue()
    $posted = [PocketVaultTrayInterop]::PostMessage(
        $registrations[0].WindowHandle,
        $callbackMessage,
        [IntPtr]([int]$registrations[0].Id),
        [IntPtr]0x0205)
    if (-not $posted) { throw 'Windows rejected the tray right-button callback for the synthetic PocketVault process.' }
    Write-Output 'WPF tray callback: dispatched WM_RBUTTONUP to the verified synthetic NotifyIcon; awaiting its production context menu.'

    $menuDeadline = [Diagnostics.Stopwatch]::StartNew()
    $exitItem = $null
    do {
        Assert-SyntheticProcessIdentity
        $exitItem = Find-VisibleTrayExitMenuItem
        if ($exitItem) { break }
        Start-Sleep -Milliseconds 100
    } while ($menuDeadline.Elapsed.TotalSeconds -lt 5)
    if (-not $exitItem) {
        $ownedWindows = Get-VisiblePocketVaultWindows
        $windowStates = @($ownedWindows | ForEach-Object { "$($_.ClassName):visible=$($_.IsVisible)" })
        Write-Output "PocketVault-owned windows after tray callback: $($windowStates -join ', ')"
        if ($script:lastTrayUiaHResult) { Write-Output "Tray popup UI Automation provider last HRESULT: $script:lastTrayUiaHResult" }
        throw 'The real tray context menu did not expose a visible Sair item owned by the synthetic PocketVault process.'
    }
    $exitItem.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Enter-Password([string] $Name, [string] $Value) {
    $element = Wait-Element $Name ([System.Windows.Automation.ControlType]::Edit)
    $valuePattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$valuePattern)) {
        $valuePattern.SetValue($Value)
        return
    }
    Activate-App
    $element.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('^a')
    [System.Windows.Forms.SendKeys]::SendWait('{BACKSPACE}')
    [System.Windows.Forms.SendKeys]::SendWait($Value)
}

function Track-AppProcess {
    if ($ManualTrayExit) { return }
    $processFile = $env:POCKETVAULT_TEST_PROCESS_TRACKING_FILE
    if (-not $processFile) { return }
    $owned = @()
    if (Test-Path -LiteralPath $processFile -PathType Leaf) {
        $existing = Get-Content -LiteralPath $processFile -Raw | ConvertFrom-Json
        if ($existing) { $owned = @($existing) }
    }
    $owned += [pscustomobject]@{ Id = $started.Id; ExecutablePath = $AppPath; StartedUtc = $started.StartTime.ToUniversalTime().ToString('O') }
    $owned | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $processFile -Encoding utf8
}

try {
    $automation = [System.Windows.Automation.AutomationElement]::RootElement
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $AppPath
    $startInfo.WorkingDirectory = Split-Path -Parent $AppPath
    $startInfo.UseShellExecute = -not $ManualTrayExit
    if ($ManualTrayExit) {
        $startInfo.EnvironmentVariables['POCKETVAULT_TEST_PROFILE_ROOT'] = $profileRoot
        [void]$startInfo.EnvironmentVariables.Remove('POCKETVAULT_DIAGNOSTIC_EXTENSION_ID')
    }
    $startupClock = [Diagnostics.Stopwatch]::StartNew()
    $started = [Diagnostics.Process]::Start($startInfo)
    if (-not $started) { throw 'PocketVault WPF process did not start.' }
    $startedUtc = $started.StartTime.ToUniversalTime()
    $null = Wait-Element 'PocketVault' ([System.Windows.Automation.ControlType]::Window)
    $startupClock.Stop()
    Write-Output "WPF startup-to-window milliseconds: $([math]::Round($startupClock.Elapsed.TotalMilliseconds, 1))"

    Track-AppProcess

    Write-Output 'WPF UI automation: launched disposable desktop process.'
    # Credentials exist only in this process and the fresh temporary vault; console output is fixed text.
    $syntheticPassword = 'PVTest' + [guid]::NewGuid().ToString('N') + 'A9'
    # The first-run Windows integration prompt is part of the real startup flow and must be
    # explicitly declined so it cannot intercept keyboard input intended for the vault.
    $startupPromptDeadline = [Diagnostics.Stopwatch]::StartNew()
    while ($startupPromptDeadline.Elapsed.TotalSeconds -lt 8) {
        $decline = Find-OptionalButton 'Agora não'
        if ($decline) { $decline.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); break }
        Start-Sleep -Milliseconds 200
    }
    $confirmationName = 'Confirmar password principal'
    Enter-Password 'Password principal' $syntheticPassword
    Enter-Password $confirmationName $syntheticPassword
    Click-Element 'Criar cofre'
    # Vault creation shows a one-time recovery key in a native Windows message box.
    # The test acknowledges it without reading or recording the recovery material.
    [void](Wait-Element 'Chave de recuperação' ([System.Windows.Automation.ControlType]::Window))
    Activate-App
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Write-Output 'WPF UI automation: synthetic recovery prompt acknowledged without reading its contents.'
    [void](Wait-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button))
    Write-Output 'WPF UI automation: vault creation and unlock succeeded.'

    if (-not $ManualTrayExit) {
    Click-Element 'Família'
    [void](Wait-Element 'Ligar a conta PocketVault a esta instalação Desktop' ([System.Windows.Automation.ControlType]::Button))
    Click-Element 'Abrir a gestão da família na Web'
    [void](Wait-Element 'Configura um endereço HTTPS válido nas definições para abrir a gestão Web.' ([System.Windows.Automation.ControlType]::Text))
    Click-Element 'Passwords'

    Click-Element 'Bloquear o cofre'
    [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
    Enter-Password 'Password principal' 'deliberately-wrong-synthetic'
    Click-Element 'Abrir cofre'
    $wrongPasswordClock = [Diagnostics.Stopwatch]::StartNew()
    $openButton = Wait-Element 'Abrir cofre' ([System.Windows.Automation.ControlType]::Button)
    do {
        if ($started.HasExited) { throw 'PocketVault exited during the wrong-password check.' }
        if (Find-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button)) {
            throw 'WPF exposed the unlocked dashboard after submitting the wrong synthetic password.'
        }
        if ($openButton.Current.IsEnabled) { break }
        Start-Sleep -Milliseconds 200
    } while ($wrongPasswordClock.Elapsed.TotalSeconds -lt 30)
    if (-not $openButton.Current.IsEnabled) { throw 'WPF did not finish the wrong-password attempt within the UI timeout.' }
    [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
    if (Find-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button)) {
        throw 'WPF exposed the unlocked dashboard after rejecting the wrong synthetic password.'
    }

    Enter-Password 'Password principal' $syntheticPassword
    Click-Element 'Abrir cofre'
    [void](Wait-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button))
    Click-Element 'Segurança'
    [void](Wait-Element 'Segurança' ([System.Windows.Automation.ControlType]::Text))

    for ($cycle = 2; $cycle -le 3; $cycle++) {
        Click-Element 'Bloquear o cofre'
        [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
        Enter-Password 'Password principal' $syntheticPassword
        Click-Element 'Abrir cofre'
        [void](Wait-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button))
        Click-Element 'Segurança'
        [void](Wait-Element 'Segurança' ([System.Windows.Automation.ControlType]::Text))
        Write-Output "WPF UI automation: lock/unlock cycle $cycle succeeded."
    }
    }

    $mainWindow = Wait-Element 'PocketVault' ([System.Windows.Automation.ControlType]::Window)
    $mainWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if ($started.WaitForExit(3000)) { throw 'PocketVault exited after the main window closed; close-to-tray behavior was not preserved.' }
    if ($ManualTrayExit) {
        Write-Output 'WPF manual validation: main window closed to tray; PocketVault remains active.'
        Write-Output 'MANUAL ACTION REQUIRED: right-click the PocketVault notification icon (including the hidden-icons overflow) and select Sair. Do not terminate the process through Task Manager.'
        Write-Output "Synthetic profile run: $(Split-Path -Leaf $profileRoot)"
        if (-not $started.WaitForExit([int]($UiTimeoutSeconds * 1000))) {
            $manualProcessLeftRunning = $true
            throw "Timed out waiting for the manual Sair action after $UiTimeoutSeconds seconds; PocketVault was left running and this is not a pass."
        }
        $started.WaitForExit()
        $originalProcessId = $started.Id
        $exitCode = $started.ExitCode
        if ($exitCode -ne 0) { throw "PocketVault ended after the manual action with exit code $exitCode; graceful shutdown was not validated." }
        if (Get-Process -Id $originalProcessId -ErrorAction SilentlyContinue) {
            throw 'The original PocketVault process ID is still present after WaitForExit.'
        }
        Write-Output 'WPF manual validation: original process exited naturally with exit code 0.'

        $dataDirectory = Join-Path $profileRoot 'data'
        $databasePath = Join-Path $dataDirectory 'vault.db'
        if (-not (Test-Path -LiteralPath $databasePath -PathType Leaf)) { throw 'The synthetic vault database is missing after shutdown.' }
        foreach ($fileName in @('vault.db', 'vault.db-wal', 'vault.db-shm', 'vault.db-journal')) {
            $candidate = Join-Path $dataDirectory $fileName
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $resourceCheck = [IO.File]::Open($candidate, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
                $resourceCheck.Dispose()
            }
        }
        Write-Output 'WPF manual validation: SQLite database and any WAL/SHM/journal files opened exclusively after process exit.'

        $started.Dispose()
        $started = [Diagnostics.Process]::Start($startInfo)
        if (-not $started) { throw 'PocketVault WPF did not restart against the same synthetic profile.' }
        $startedUtc = $started.StartTime.ToUniversalTime()
        [void](Wait-Element 'PocketVault' ([System.Windows.Automation.ControlType]::Window))
        $restartPromptDeadline = [Diagnostics.Stopwatch]::StartNew()
        while ($restartPromptDeadline.Elapsed.TotalSeconds -lt 8) {
            $decline = Find-OptionalButton 'Agora não'
            if ($decline) { $decline.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); break }
            Start-Sleep -Milliseconds 200
        }
        [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
        Enter-Password 'Password principal' $syntheticPassword
        Click-Element 'Abrir cofre'
        [void](Wait-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button))
        Click-Element 'Segurança'
        [void](Wait-Element 'Segurança' ([System.Windows.Automation.ControlType]::Text))
        Click-Element 'Bloquear o cofre'
        [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
        $manualReopenedAndLocked = $true
        Write-Output 'WPF manual validation: same synthetic vault reopened, unlocked, navigated, and left locked for review.'
        Write-Output 'WPF manual tray validation: PASS (manual Sair, natural process exit code 0, exclusive vault-file access, per-vault single-instance reacquisition, same-vault unlock and navigation). The restarted synthetic app remains open and locked.'
    } else {
        Write-Output 'WPF UI automation: main window closed to tray; process remained active.'
        Exit-ThroughRealTrayMenu
        if (-not $started.WaitForExit(30000)) { throw 'PocketVault did not exit gracefully after invoking the real tray Sair menu item.' }
        $started.Refresh()
        if ($started.ExitCode -ne 0) { throw "PocketVault ended after the tray Sair action with exit code $($started.ExitCode)." }
        Write-Output 'WPF UI automation: real tray Sair action completed and the original process exited gracefully.'
        Assert-SyntheticVaultResourcesReleased
        $started.Dispose()
        $started = [Diagnostics.Process]::Start($startInfo)
        if (-not $started) { throw 'PocketVault WPF process did not restart.' }
        $startedUtc = $started.StartTime.ToUniversalTime()
        Track-AppProcess
        [void](Wait-Element 'PocketVault' ([System.Windows.Automation.ControlType]::Window))
        [void](Wait-Element 'Password principal' ([System.Windows.Automation.ControlType]::Edit))
        Enter-Password 'Password principal' $syntheticPassword
        Click-Element 'Abrir cofre'
        [void](Wait-Element 'Passwords' ([System.Windows.Automation.ControlType]::Button))
        Click-Element 'Segurança'
        [void](Wait-Element 'Segurança' ([System.Windows.Automation.ControlType]::Text))
        Exit-ThroughRealTrayMenu
        if (-not $started.WaitForExit(30000)) { throw 'PocketVault did not exit gracefully from the unlocked dashboard after tray Sair.' }
        $started.Refresh()
        if ($started.ExitCode -ne 0) { throw "PocketVault ended after unlocked tray Sair with exit code $($started.ExitCode)." }
        Assert-SyntheticVaultResourcesReleased
        Write-Output 'WPF UI automation: PASS (synthetic vault create/unlock, wrong-password rejection, three lock/unlock cycles, tray close/lock, real tray Sair while locked, natural exit, same-vault restart/unlock/navigation, real tray Sair while unlocked, natural exit; synthetic credentials only).'
    }
}
finally {
    $syntheticPassword = $null
    if ($started -and -not $started.HasExited) {
        if ($ManualTrayExit) {
            if ($manualProcessLeftRunning) {
                Write-Warning 'WPF manual validation timed out; the original synthetic process was left running for manual inspection.'
            } elseif ($manualReopenedAndLocked) {
                Write-Warning 'WPF manual validation leaves its restarted synthetic process open and locked; it is not terminated by the harness.'
            } else {
                Write-Warning 'WPF manual validation ended before its completion checks; the synthetic process was left running for manual inspection.'
            }
        } else {
            Write-Warning 'WPF UI automation teardown: force-stopping the harness-owned synthetic process after an incomplete run; this is not evidence of graceful exit.'
            try {
                $started.Kill($true)
                $exited = $started.WaitForExit(10000)
                if (-not $exited) { Write-Warning 'The synthetic process did not exit after the handle-scoped teardown request; no PID-based fallback was attempted.' }
            } catch { Write-Warning 'Handle-scoped teardown failed; no PID-based fallback was attempted.' }
        }
    }
    if ($started) { $started.Dispose() }
}
