; Less Retarded File Manager - Inno Setup definition. ASCII only.
; Per-user install. Admin carve-out declared: the app itself
; requires administrator at runtime for raw NTFS volume access;
; the installer does not need admin to place files.
#define MyAppName "Less Retarded File Manager"
#define MyAppVersion "0.1.3"
#define MyAppPublisher "Penny Admixture"
#define MyAppExeName "LessRetardedFileManager.exe"

[Setup]
AppId={{B7C41D52-9E6A-4F03-A2D8-5C1E7F90A6B4}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\LessRetardedFileManager
DefaultGroupName=Penny Admixture
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename=LessRetardedFileManager-Setup-v{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "README-ELLIOTT.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme

[Dirs]
Name: "{localappdata}\LessRetardedFileManager"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; AppUserModelID: "PennyAdmixture.LessRetardedFileManager"
Name: "{group}\Readme - Less Retarded File Manager"; Filename: "{app}\README-ELLIOTT.txt"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; AppUserModelID: "PennyAdmixture.LessRetardedFileManager"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: postinstall nowait skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    SaveStringToFile(ExpandConstant('{localappdata}\LessRetardedFileManager\update-mode.txt'), 'binary', False);
end;
