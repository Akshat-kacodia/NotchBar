; NotchBar-Setup.exe: one file that installs NotchBar for the current user.
; GitHub builds it with Inno Setup (see .github/workflows/mac.yml). To build it by hand,
; run build.bat first, then: ISCC.exe /DAppVersion=1.2 installer\NotchBar.iss

#ifndef AppVersion
  #define AppVersion "1.0"
#endif

[Setup]
AppId={{7B3C2E8A-4F1D-4C5B-9E2A-6D8F1A0B3C47}
AppName=NotchBar
AppVersion={#AppVersion}
AppVerName=NotchBar {#AppVersion}
AppPublisher=Akshat Kacodia
AppPublisherURL=https://akshat-kacodia.github.io/NotchBar/
AppSupportURL=https://github.com/Akshat-kacodia/NotchBar
AppUpdatesURL=https://akshat-kacodia.github.io/NotchBar/
; Installs into the user's own folder, so Windows does not ask for an administrator.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\NotchBar
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=NotchBar-Setup
SetupIconFile=..\assets\NotchBar.ico
UninstallDisplayIcon={app}\NotchBar.exe
UninstallDisplayName=NotchBar
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Add NotchBar to the desktop"
Name: "startup"; Description: "Start NotchBar when Windows starts"

[Files]
Source: "..\NotchBar.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NotchBar.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NotchBarHook.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\NotchBar"; Filename: "{app}\NotchBar.exe"; Comment: "A notch for Windows"
Name: "{autodesktop}\NotchBar"; Filename: "{app}\NotchBar.exe"; Comment: "A notch for Windows"; Tasks: desktopicon

[Registry]
; The same entry as "Start with Windows" in NotchBar's Settings.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NotchBar"; ValueData: """{app}\NotchBar.exe"" --startup"; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\NotchBar.exe"; Description: "Start NotchBar now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/im NotchBar.exe /f"; Flags: runhidden; RunOnceId: "StopNotchBar"
; Takes NotchBar out of Claude Code's settings and out of Windows startup.
Filename: "{app}\NotchBar.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "CleanUp"

[Code]
// Closes a running NotchBar so its files can be replaced during an update.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/im NotchBar.exe /f', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

// Notes, plans, pins and files live in the data folder. Keep them unless the person says otherwise.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Data := ExpandConstant('{app}\data');
    if DirExists(Data) and not UninstallSilent then
      if MsgBox('Also delete your NotchBar notes, plans and pinned items?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(Data, True, True, True);
        RemoveDir(ExpandConstant('{app}'));
      end;
  end;
end;
