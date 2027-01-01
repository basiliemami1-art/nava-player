; Inno Setup script — Nava Player
; Build:  ISCC.exe installer\NavaPlayer.iss   (after "dotnet publish" into dist\app)

#define AppName "Nava Player"
#define AppVersion "2.6.0"
#define AppExe "NavaPlayer.exe"
; A trial build comes from its own folder: ISCC /DSourceDir=... /F<name>
#ifndef SourceDir
  #define SourceDir "..\dist\app-" + AppVersion
#endif
; Windows remembers icons by file name: after an update the desktop kept showing the icon of the old version.
; Shortcuts and file types therefore point to this file. Give it a new name whenever the drawing changes.
#define IconFile "nava-echo.ico"

[Setup]
AppId={{6C9D2B1E-4A7F-4B53-9E2A-5D1F8C3B7A10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Nava
AppComments=Media player with YouTube, live TV and smart subtitles in your language
DefaultDirName={autopf}\Nava Player
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Per-user install by default (no admin needed); the user may choose all users.
PrivilegesRequired=lowest
; "commandline" lets winget choose with /CURRENTUSER or /ALLUSERS; updates reuse the previous choice
PrivilegesRequiredOverridesAllowed=commandline dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=NavaPlayer-Setup-{#AppVersion}
SetupIconFile=..\src\NavaPlayer\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "assoc"; Description: "Add Nava Player to ""Open with"" for video and audio files"; GroupDescription: "Windows integration:"

[InstallDelete]
; What earlier versions installed and this one no longer ships (removed before the new files are copied).
; Only files that Nava's own setup put there, by name: whatever else is in the folder stays.
; .NET names this one after its exact build, so every update left the previous one behind
Type: files; Name: "{app}\mscordaccore_amd64_amd64_*.dll"
; Windows Forms, until 1.9 (.NET 8)
Type: files; Name: "{app}\Microsoft.VisualBasic.Forms.dll"
Type: files; Name: "{app}\System.Design.dll"
Type: files; Name: "{app}\System.Drawing.Design.dll"
Type: files; Name: "{app}\System.Windows.Forms.dll"
Type: files; Name: "{app}\System.Windows.Forms.Design.dll"
Type: files; Name: "{app}\System.Windows.Forms.Design.Editors.dll"
Type: files; Name: "{app}\System.Windows.Forms.Primitives.dll"
Type: files; Name: "{app}\WindowsFormsIntegration.dll"
; earlier ways of drawing the video, and debugging symbols
Type: files; Name: "{app}\libEGL.dll"
Type: files; Name: "{app}\libGLESv2.dll"
Type: files; Name: "{app}\Vortice.Direct3D9.dll"
Type: files; Name: "{app}\Vortice.Direct3D11.dll"
Type: files; Name: "{app}\NavaPlayer.pdb"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\NavaPlayer\Assets\app.ico"; DestDir: "{app}"; DestName: "{#IconFile}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#IconFile}"; Comment: "Media player"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#IconFile}"; Tasks: desktopicon

[Registry]
; ProgID + "Open with" entries (HKCU when installed per-user, HKLM for all users)
Root: HKA; Subkey: "Software\Classes\NavaPlayer.Media"; ValueType: string; ValueName: ""; ValueData: "Nava Player media"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\NavaPlayer.Media\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#IconFile}"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\NavaPlayer.Media\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Nava Player"; Tasks: assoc
Root: HKA; Subkey: "Software\NavaPlayer\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Nava Player"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\NavaPlayer\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Media player with YouTube, live TV and smart subtitles in your language"; Tasks: assoc
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "NavaPlayer"; ValueData: "Software\NavaPlayer\Capabilities"; Flags: uninsdeletevalue; Tasks: assoc
#define Ext(E) \
  "Root: HKA; Subkey: ""Software\Classes\" + E + "\OpenWithProgids""; ValueType: string; ValueName: ""NavaPlayer.Media""; ValueData: """"; Flags: uninsdeletevalue; Tasks: assoc" + NewLine + \
  "Root: HKA; Subkey: ""Software\NavaPlayer\Capabilities\FileAssociations""; ValueType: string; ValueName: """ + E + """; ValueData: ""NavaPlayer.Media""; Tasks: assoc" + NewLine
#emit Ext(".mkv") + Ext(".mp4") + Ext(".m4v") + Ext(".avi") + Ext(".mov") + Ext(".wmv") + Ext(".webm") + Ext(".flv") + Ext(".ts") + Ext(".m2ts") + Ext(".mts") + Ext(".mpg") + Ext(".mpeg") + Ext(".vob") + Ext(".3gp") + Ext(".ogv") + Ext(".rmvb") + Ext(".asf") + Ext(".divx")
#emit Ext(".mp3") + Ext(".flac") + Ext(".m4a") + Ext(".aac") + Ext(".ogg") + Ext(".opus") + Ext(".wav") + Ext(".wma") + Ext(".ape") + Ext(".mka") + Ext(".ac3") + Ext(".dts") + Ext(".m3u") + Ext(".m3u8")

[Run]
; Icons pinned to the taskbar still name the program itself: ask Windows to read them again.
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden runasoriginaluser skipifdoesntexist
; Phone remote: TCP 8765, this program only, devices on the same local subnet only (Windows often marks home networks "Public").
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Nava Player (phone remote)"""; Flags: runhidden; Check: IsAdminInstallMode
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Nava Player (phone remote)"" dir=in action=allow program=""{app}\{#AppExe}"" protocol=TCP localport=8765 remoteip=localsubnet profile=private,public enable=yes"; Flags: runhidden; Check: IsAdminInstallMode; StatusMsg: "Allowing the phone remote through Windows Firewall..."
Filename: "{app}\{#AppExe}"; Description: "Launch Nava Player"; Flags: nowait postinstall skipifsilent
; An in-app update runs this setup with /SILENT /NAVARELAUNCH: open Nava again when it is done.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchAfterUpdate

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Nava Player (phone remote)"""; Flags: runhidden; Check: IsAdminInstallMode; RunOnceId: "NavaRemoteFirewall"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\tools"

[Code]
function RelaunchAfterUpdate: Boolean;
begin
  Result := WizardSilent and (Pos('/NAVARELAUNCH', Uppercase(GetCmdTail)) > 0);
end;

// Inno 6 list glyphs can be clipped on mixed-DPI desktops. Native controls
// follow the window DPI. Keep Inno's task model for /TASKS, upgrades and silent installs.
var
  ShortcutBox, AssociationBox, LaunchBox: TNewCheckBox;

procedure ChoiceChanged(Sender: TObject);
begin
  if Sender = ShortcutBox then WizardForm.TasksList.Checked[1] := ShortcutBox.Checked
  else if Sender = AssociationBox then WizardForm.TasksList.Checked[3] := AssociationBox.Checked
  else if Sender = LaunchBox then WizardForm.RunList.Checked[0] := LaunchBox.Checked;
end;

procedure ShowChoice(var Box: TNewCheckBox; List: TNewCheckListBox; Index, Row: Integer);
begin
  if Box = nil then begin
    Box := TNewCheckBox.Create(WizardForm);
    Box.Parent := List.Parent;
    Box.Anchors := [akLeft, akTop, akRight];
    Box.Caption := List.ItemCaption[Index];
    Box.OnClick := @ChoiceChanged;
  end;
  Box.SetBounds(List.Left, List.Top + Row * ScaleY(34), List.Width, ScaleY(30));
  Box.Checked := List.Checked[Index];
  Box.Enabled := List.ItemEnabled[Index];
  Box.Visible := True;
end;

procedure CurPageChanged(ID: Integer);
begin
  if WizardSilent then Exit;
  if (ID = wpSelectTasks) and (WizardForm.TasksList.Items.Count = 4) then begin
    ShowChoice(ShortcutBox, WizardForm.TasksList, 1, 0);
    ShowChoice(AssociationBox, WizardForm.TasksList, 3, 1);
    WizardForm.TasksList.Visible := False;
  end;
  if (ID = wpFinished) and (WizardForm.RunList.Items.Count = 1) then begin
    ShowChoice(LaunchBox, WizardForm.RunList, 0, 0);
    WizardForm.RunList.Visible := False;
  end;
end;
