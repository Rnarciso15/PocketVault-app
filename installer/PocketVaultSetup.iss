#ifndef AppVersion
  #define AppVersion "0.5.2-alpha.1"
#endif
#ifndef FileVersion
  #define FileVersion "0.5.2.0"
#endif
#ifndef PayloadPath
  #error "Defina PayloadPath com a pasta publicada win-x64 do PocketVault."
#endif
#ifndef SetupOutputDir
  #error "Defina SetupOutputDir com uma pasta de saída nova."
#endif

[Setup]
AppId={{437AB5A8-EF40-41F1-B575-183353C68160}
AppName=PocketVault
AppVersion={#AppVersion}
AppPublisher=PocketVault
AppPublisherURL=https://pocketvault.org
AppSupportURL=https://pocketvault.org
DefaultDirName={localappdata}\Programs\PocketVault
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
Uninstallable=yes
UsePreviousAppDir=yes
UninstallLogMode=append
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\src\PocketVault.App\Assets\PocketVault.MultiSize.ico
UninstallDisplayIcon={app}\PocketVault.App.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir="{#SetupOutputDir}"
OutputBaseFilename=PocketVaultSetup
VersionInfoCompany=PocketVault
VersionInfoDescription=Instalador do PocketVault para Windows x64
VersionInfoProductName=PocketVault
VersionInfoVersion={#FileVersion}
VersionInfoProductVersion={#FileVersion}

[Languages]
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopShortcutDescription}"; GroupDescription: "{cm:AdditionalShortcuts}"; Flags: unchecked

[Files]
Source: "{#PayloadPath}\*"; DestDir: "{app}"; Excludes: "PocketVault.manifest.json"; Flags: ignoreversion recursesubdirs createallsubdirs
; AGPL-3.0-only (ADR-0092): licença, avisos e licenças de terceiros acompanham o instalador, fora da raiz do payload.
Source: "..\LICENSE"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\NOTICE"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\PocketVault"; Filename: "{app}\PocketVault.App.exe"; WorkingDir: "{app}"; Comment: "Cofre local cifrado"
Name: "{autodesktop}\PocketVault"; Filename: "{app}\PocketVault.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon; Comment: "Cofre local cifrado"

[Run]
Filename: "{app}\PocketVault.App.exe"; Description: "{cm:LaunchPocketVault}"; Flags: nowait postinstall skipifsilent runasoriginaluser unchecked

[CustomMessages]
portuguese.DesktopShortcutDescription=Criar um atalho no ambiente de trabalho
portuguese.AdditionalShortcuts=Atalhos adicionais:
portuguese.LaunchPocketVault=Iniciar o PocketVault
portuguese.LegacyMsiDetected=Foi encontrada uma instalação anterior do PocketVault feita pelo MSI de pré-lançamento. Para evitar duas entradas de desinstalação, remova essa instalação em Definições > Aplicações e execute novamente este assistente. Os cofres e as configurações em %LOCALAPPDATA%\PocketVault não são removidos.
portuguese.LegacyMsiCheckFailed=Não foi possível verificar se existe uma instalação MSI anterior. Por segurança, a instalação foi cancelada. Consulte o suporte do PocketVault.
english.DesktopShortcutDescription=Create a desktop shortcut
english.AdditionalShortcuts=Additional shortcuts:
english.LaunchPocketVault=Launch PocketVault
english.LegacyMsiDetected=A previous PocketVault pre-release MSI installation was found. To avoid duplicate uninstall entries, remove that installation in Settings > Apps and run this wizard again. Vaults and settings in %LOCALAPPDATA%\PocketVault are not removed.
english.LegacyMsiCheckFailed=The installer could not check for a previous MSI installation. Setup was cancelled for safety. Contact PocketVault support.

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  try
    if IsMsiProductInstalled('{08A279A8-3DE0-4EB5-8D2D-650B2E39E139}', PackVersionComponents(0, 0, 0, 0)) then
    begin
      MsgBox(CustomMessage('LegacyMsiDetected'), mbError, MB_OK);
      Result := False;
    end;
  except
    MsgBox(CustomMessage('LegacyMsiCheckFailed'), mbError, MB_OK);
    Result := False;
  end;
end;
