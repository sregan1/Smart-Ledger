; Builds the Windows installer.  Run installer\build.ps1, which prepares the files first.
#ifndef Version
  #error Run installer\build.ps1 instead of compiling this directly.
#endif
; Never change this.  Windows uses it to recognize an update.
#define Id "{6D0B8C52-6E0B-4E0E-9C1C-6B8E3B7F5A11}"
#define Service "SmartLedger"
#define Url "http://localhost:5185"
; Its quotes are doubled twice: once for this line, and once for the quoted values it goes into.
#define PickFolder "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File """"{app}\backup-folder.ps1"""""

[Setup]
AppId={{#Id}
AppName=Smart Ledger
AppVersion={#Version}
VersionInfoVersion={#Version}
AppPublisher=Smart Ledger
DefaultDirName={autopf}\Smart Ledger
; No questions: approve the Windows prompt, and it installs and opens.
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=SmartLedger.ico
UninstallDisplayIcon={app}\SmartLedger.ico
WizardStyle=modern dynamic
OutputDir=Output
; Always the same name, so one download link keeps working.
OutputBaseFilename=SmartLedger-Setup
; The service is stopped below, so nothing should be in use.
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[InstallDelete]
; Files from an earlier version that the new one may not have.
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "SmartLedger.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "backup-folder.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Smart Ledger"; Filename: "{#Url}"; IconFilename: "{app}\SmartLedger.ico"
Name: "{autoprograms}\Smart Ledger backup folder"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "{#PickFolder}"; IconFilename: "{app}\SmartLedger.ico"; Flags: runminimized

[Registry]
; Lets the service write to the Windows event log, where to look when it won't start.
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Services\EventLog\Application\SmartLedger.Server"; ValueType: expandsz; ValueName: "EventMessageFile"; ValueData: "{app}\System.Diagnostics.EventLog.Messages.dll"; Flags: uninsdeletekey
; Lets "Pick a folder" on the Backups page open that window.  It takes nothing from the page, and the browser asks first.
Root: HKLM; Subkey: "Software\Classes\smartledger-folder"; ValueType: string; ValueData: "Smart Ledger backup folder"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\smartledger-folder"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKLM; Subkey: "Software\Classes\smartledger-folder\shell\open\command"; ValueType: string; ValueData: """{sys}\WindowsPowerShell\v1.0\powershell.exe"" {#PickFolder}"

[Code]
var
  Stopped, Finished, Running: Boolean;

function Run(const Tool, Params: String): Integer;
begin
  if not Exec(ExpandConstant('{sys}\') + Tool, Params, '', SW_HIDE, ewWaitUntilTerminated, Result) then Result := -1;
  Log(Format('%s %s: %d', [Tool, Params, Result]));
end;

procedure Need(const Tool, Params, Problem: String);
begin
  if Run(Tool, Params) <> 0 then RaiseException(Problem);
end;

function ServiceExists: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\{#Service}');
end;

function InitializeSetup: Boolean;
var
  Installed: String;
  Old, New: Int64;
begin
  Result := True;
  if RegQueryStringValue(HKA, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Id}_is1', 'DisplayVersion', Installed)
    and StrToVersion(Installed, Old) and StrToVersion('{#Version}', New) and (ComparePackedVersion(Old, New) > 0) then
  begin
    SuppressibleMsgBox('A newer version, ' + Installed + ', is already installed.  This older one may not be able to read your books, so it won''t be installed.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  if ServiceExists then
  begin
    // 2 means it wasn't running.
    Code := Run('net.exe', 'stop {#Service}');
    Stopped := Code = 0;
    if (Code <> 0) and (Code <> 2) then Result := 'Smart Ledger couldn''t be stopped.  Restart your computer, then try again.';
  end;
end;

function Answers: Boolean;
var
  Http: Variant;
  I: Integer;
begin
  Result := False;
  for I := 1 to 60 do
  begin
    try
      Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
      Http.Open('GET', '{#Url}/api/health', False);
      Http.Send('');
      Result := Http.Status = 200;
    except
    end;
    if Result then exit;
    Sleep(500);
  end;
end;

procedure SetUpService;
var
  Data, Settings: String;
  IsNew: Boolean;
begin
  Data := ExpandConstant('{commonappdata}\SmartLedger');
  IsNew := not ServiceExists;
  // It runs under its own account, which can reach your books and little else.
  Settings := '{#Service} binPath= "\"' + ExpandConstant('{app}\SmartLedger.Server.exe') + '\"" start= auto obj= "NT SERVICE\{#Service}" DisplayName= "Smart Ledger"';
  if IsNew then Need('sc.exe', 'create ' + Settings, 'The Smart Ledger service couldn''t be added.')
  else Need('sc.exe', 'config ' + Settings, 'The Smart Ledger service couldn''t be updated.');
  Run('sc.exe', 'description {#Service} "Keeps your books and shows them in your browser."');
  Run('sc.exe', 'failure {#Service} reset= 86400 actions= restart/5000/restart/30000//');

  if not ForceDirectories(Data) then RaiseException('The folder for your books couldn''t be created.');
  if IsNew then
  begin
    // Any user can add folders there, so take over one that already exists.
    Need('icacls.exe', '"' + Data + '" /setowner *S-1-5-32-544 /T /L /Q', 'The folder for your books couldn''t be protected.');
    Need('icacls.exe', '"' + Data + '" /reset /T /L /Q', 'The folder for your books couldn''t be protected.');
  end;
  // The system, administrators, and the service.  Nobody else.
  Need('icacls.exe', '"' + Data + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F "NT SERVICE\{#Service}:(OI)(CI)F" /Q', 'The folder for your books couldn''t be protected.');
  Run('net.exe', 'start {#Service}');
  Running := Answers;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    WizardForm.StatusLabel.Caption := 'Starting Smart Ledger...';
    try
      SetUpService;
    except
      Log(GetExceptionMessage);
      SuppressibleMsgBox(GetExceptionMessage, mbError, MB_OK, IDOK);
    end;
    Finished := True;
    // Opened as the person who started setup, not as the administrator who approved it.
    if Running and not WizardSilent then ShellExecAsOriginalUser('open', '{#Url}', '', '', SW_SHOWNORMAL, ewNoWait, Code);
    if not Running then
      SuppressibleMsgBox('Smart Ledger was installed but didn''t start.  Restart your computer and open it from the Start menu.' + #13#10#13#10 +
        'If it still doesn''t open, look in Event Viewer under Windows Logs, Application, for "SmartLedger.Server".', mbError, MB_OK, IDOK);
  end;
end;

// Inno Setup shows its "Ready to Install" page when it would be the only one, whatever the settings say.
// The Windows prompt was already approved, so there's nothing left to ask.
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpReady) and not WizardSilent then
    // $F5 is a button click.  It's sent for later, because the window isn't ready for one yet.
    PostMessage(WizardForm.NextButton.Handle, $F5, 0, 0);
end;

// Canceled partway through an update, so put things back.
procedure DeinitializeSetup;
begin
  if Stopped and not Finished then Run('net.exe', 'start {#Service}');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    Run('net.exe', 'stop {#Service}');
    Run('sc.exe', 'delete {#Service}');
  end;
  if CurUninstallStep = usPostUninstall then
    SuppressibleMsgBox('Smart Ledger was removed.  Your books and backups are still in ' + ExpandConstant('{commonappdata}\SmartLedger') + '.' + #13#10#13#10 +
      'If you install it again, it will pick up where you left off.', mbInformation, MB_OK, IDOK);
end;
