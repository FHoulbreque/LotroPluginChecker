; Inno Setup 6 installer for LOTRO Plugin Checker.
; Version and paths are supplied by scripts/build-release.ps1.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0-beta.3"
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
; Only shown when an older LOTRO Plugin Checker installation is found.
; Unchecked by default; user data is kept unless explicitly requested.
Name: "resetuserdata"; Description: "{cm:ResetUserData}"; GroupDescription: "{cm:UpdateOptionsGroup}"; Flags: unchecked; Check: IsUpgrade

[Files]
Source: "{#MyAppSourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[CustomMessages]
UpdateOptionsGroup=Upgrade options
english.UpdateOptionsGroup=Upgrade options
english.ResetUserData=Also delete existing settings, caches and backups (optional reset)
english.UninstallDataPrompt=Choose whether to keep or delete your application data before uninstalling LOTRO Plugin Checker.
english.UninstallDeleteDataCheck=Also delete settings, caches and backups
english.UninstallContinueButton=Uninstall
french.UpdateOptionsGroup=Options de mise à jour
french.ResetUserData=Effacer aussi les réglages, caches et sauvegardes existants (réinitialisation facultative)
french.UninstallDataPrompt=Choisissez si vous souhaitez conserver ou supprimer les données de l’application avant de désinstaller LOTRO Plugin Checker.
french.UninstallDeleteDataCheck=Supprimer aussi les réglages, caches et sauvegardes
french.UninstallContinueButton=Désinstaller
german.UpdateOptionsGroup=Update-Optionen
german.ResetUserData=Auch vorhandene Einstellungen, Caches und Sicherungen löschen (optionaler Reset)
german.UninstallDataPrompt=Wählen Sie vor dem Deinstallieren von LOTRO Plugin Checker, ob die Anwendungsdaten behalten oder gelöscht werden sollen.
german.UninstallDeleteDataCheck=Auch Einstellungen, Caches und Sicherungen löschen
german.UninstallContinueButton=Deinstallieren
spanish.UpdateOptionsGroup=Opciones de actualización
spanish.ResetUserData=Eliminar también los ajustes, la caché y las copias existentes (reinicio opcional)
spanish.UninstallDataPrompt=Elija si desea conservar o eliminar los datos de la aplicación antes de desinstalar LOTRO Plugin Checker.
spanish.UninstallDeleteDataCheck=Eliminar también ajustes, caché y copias de seguridad
spanish.UninstallContinueButton=Desinstalar
italian.UpdateOptionsGroup=Opzioni di aggiornamento
italian.ResetUserData=Eliminare anche impostazioni, cache e backup esistenti (ripristino facoltativo)
italian.UninstallDataPrompt=Scegli se conservare o eliminare i dati dell’applicazione prima di disinstallare LOTRO Plugin Checker.
italian.UninstallDeleteDataCheck=Eliminare anche impostazioni, cache e backup
italian.UninstallContinueButton=Disinstalla

[Code]
var
  DeleteUserDataOnUninstall: Boolean;

function IsUpgrade(): Boolean;
var
  UninstallKey: String;
begin
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{36B5C274-5D08-4364-8ADE-BB99D22EDF94}_is1';
  Result := RegKeyExists(HKCU, UninstallKey) or RegKeyExists(HKLM, UninstallKey);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('resetuserdata') then
  begin
    Log('Resetting user data because resetuserdata was selected during upgrade.');
    DelTree(ExpandConstant('{localappdata}\LotroPluginChecker'), True, True, True);
  end;
end;

procedure InitializeUninstallProgressForm();
var
  UninstallPage: TNewNotebookPage;
  UninstallButton: TNewButton;
  DeleteUserDataCheckbox: TNewCheckBox;
  OriginalPageNameLabel: String;
  OriginalPageDescriptionLabel: String;
  OriginalCancelButtonEnabled: Boolean;
  OriginalCancelButtonModalResult: Integer;
  Ctrl: TWinControl;
begin
  DeleteUserDataOnUninstall := False;
  if UninstallSilent then exit;

  Ctrl := UninstallProgressForm.CancelButton;
  UninstallButton := TNewButton.Create(UninstallProgressForm);
  UninstallButton.Parent := UninstallProgressForm;
  UninstallButton.Left := Ctrl.Left - Ctrl.Width - ScaleX(10);
  UninstallButton.Top := Ctrl.Top;
  UninstallButton.Width := Ctrl.Width;
  UninstallButton.Height := Ctrl.Height;
  UninstallButton.TabOrder := Ctrl.TabOrder;
  UninstallButton.Caption := ExpandConstant('{cm:UninstallContinueButton}');
  UninstallButton.ModalResult := mrOK;
  UninstallProgressForm.CancelButton.TabOrder := UninstallButton.TabOrder + 1;

  UninstallPage := TNewNotebookPage.Create(UninstallProgressForm);
  UninstallPage.Notebook := UninstallProgressForm.InnerNotebook;
  UninstallPage.Parent := UninstallProgressForm.InnerNotebook;
  UninstallPage.Align := alClient;
  UninstallProgressForm.InnerNotebook.ActivePage := UninstallPage;

  Ctrl := UninstallProgressForm.StatusLabel;
  with TNewStaticText.Create(UninstallProgressForm) do
  begin
    Parent := UninstallPage;
    Left := Ctrl.Left;
    Top := Ctrl.Top;
    Width := UninstallProgressForm.InnerNotebook.Width - Ctrl.Left - ScaleX(24);
    Height := ScaleY(44);
    AutoSize := False;
    WordWrap := True;
    Caption := ExpandConstant('{cm:UninstallDataPrompt}');
  end;

  DeleteUserDataCheckbox := TNewCheckBox.Create(UninstallProgressForm);
  DeleteUserDataCheckbox.Parent := UninstallPage;
  DeleteUserDataCheckbox.Left := Ctrl.Left;
  DeleteUserDataCheckbox.Top := Ctrl.Top + ScaleY(56);
  DeleteUserDataCheckbox.Width := UninstallProgressForm.InnerNotebook.Width - Ctrl.Left - ScaleX(24);
  DeleteUserDataCheckbox.Caption := ExpandConstant('{cm:UninstallDeleteDataCheck}');
  DeleteUserDataCheckbox.Checked := False;

  OriginalPageNameLabel := UninstallProgressForm.PageNameLabel.Caption;
  OriginalPageDescriptionLabel := UninstallProgressForm.PageDescriptionLabel.Caption;
  OriginalCancelButtonEnabled := UninstallProgressForm.CancelButton.Enabled;
  OriginalCancelButtonModalResult := UninstallProgressForm.CancelButton.ModalResult;
  UninstallProgressForm.PageNameLabel.Caption := '';
  UninstallProgressForm.PageDescriptionLabel.Caption := '';
  UninstallProgressForm.CancelButton.Enabled := True;
  UninstallProgressForm.CancelButton.ModalResult := mrCancel;

  if UninstallProgressForm.ShowModal = mrCancel then Abort;

  DeleteUserDataOnUninstall := DeleteUserDataCheckbox.Checked;
  UninstallButton.Visible := False;
  UninstallProgressForm.PageNameLabel.Caption := OriginalPageNameLabel;
  UninstallProgressForm.PageDescriptionLabel.Caption := OriginalPageDescriptionLabel;
  UninstallProgressForm.CancelButton.Enabled := OriginalCancelButtonEnabled;
  UninstallProgressForm.CancelButton.ModalResult := OriginalCancelButtonModalResult;
  UninstallProgressForm.InnerNotebook.ActivePage := UninstallProgressForm.InstallingPage;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and DeleteUserDataOnUninstall then
    DelTree(ExpandConstant('{localappdata}\LotroPluginChecker'), True, True, True);
end;
