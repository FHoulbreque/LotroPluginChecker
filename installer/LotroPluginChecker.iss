; Inno Setup 6 installer for LOTRO Plugin Checker.
; Version and paths are supplied by scripts/build-release.ps1.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0-beta.1"
#endif
#ifndef MyAppVersionNumeric
  #define MyAppVersionNumeric "1.0.0.0"
#endif
#ifndef MyAppSourceDir
  #define MyAppSourceDir "..\artifacts\publish\win-x64"
#endif
#ifndef MyAppOutputDir
  #define MyAppOutputDir "..\artifacts\installer"
#endif

#define MyAppName "LOTRO Plugin Checker"
#define MyAppPublisher "François Houlbrèque"
#define MyAppURL "https://github.com/FHoulbreque/LotroPluginChecker"
#define MyAppExeName "LotroPluginChecker.exe"

[Setup]
AppId={{36B5C274-5D08-4364-8ADE-BB99D22EDF94}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersionNumeric}
VersionInfoProductVersion={#MyAppVersionNumeric}
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} Setup
VersionInfoCompany={#MyAppPublisher}
DefaultDirName={autopf}\LotroPluginChecker
DefaultGroupName={#MyAppName}
DisableDirPage=no
DisableProgramGroupPage=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#MyAppOutputDir}
OutputBaseFilename=LotroPluginChecker-Setup-{#MyAppVersion}
SetupIconFile=..\LotroPluginChecker\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
LicenseFile=..\LICENSE
SetupLogging=yes
; Same AppId and data directory: reinstall/upgrade in place without touching
; %LOCALAPPDATA%\LotroPluginChecker (which is independent of the install mode).
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
; Renamed from "deleteuserdata" so upgrades from older builds do not inherit
; its old checked-by-default state. User data is kept unless explicitly requested.
Name: "deleteuserdata_optin"; Description: "{cm:DeleteUserData}"; GroupDescription: "{cm:DeleteUserDataGroup}"; Flags: unchecked

[Files]
Source: "{#MyAppSourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\LotroPluginChecker"; Tasks: deleteuserdata_optin

[CustomMessages]
DeleteUserDataGroup=Uninstallation options
english.DeleteUserData=Also delete application settings, caches and backups when uninstalling
french.DeleteUserDataGroup=Options de désinstallation
french.DeleteUserData=Supprimer aussi les réglages, caches et sauvegardes de l’application lors de la désinstallation
german.DeleteUserDataGroup=Deinstallationsoptionen
german.DeleteUserData=Auch Einstellungen, Cache und Sicherungen der Anwendung bei der Deinstallation löschen
spanish.DeleteUserDataGroup=Opciones de desinstalación
spanish.DeleteUserData=Eliminar también los ajustes, la caché y las copias de la aplicación al desinstalar
italian.DeleteUserDataGroup=Opzioni di disinstallazione
italian.DeleteUserData=Eliminare anche impostazioni, cache e backup dell’applicazione durante la disinstallazione
