[Setup]
AppId={{7E1B6C52-0B7B-4C39-9A53-6B0C5C2B4E10}
AppName=VCG Capture
AppVersion=0.10.2
DefaultDirName={localappdata}\Programs\VCG Capture
DefaultGroupName=VCG Capture
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=dist
OutputBaseFilename=VCGCapture-Setup
Compression=lzma2
WizardStyle=modern
UsePreviousAppDir=no
UsePreviousGroup=no
SetupIconFile=src\Assets\vcg-capture.ico
UninstallDisplayIcon={app}\VCGCapture.exe
; The app was called Easy Tape Capture before 0.9. Only its own files and shortcuts are removed; recordings and settings stay.
[InstallDelete]
Type: files; Name: "{localappdata}\Programs\Easy Tape Capture\EasyTapeCapture.exe"
Type: files; Name: "{localappdata}\Programs\Easy Tape Capture\EasyTapeCapture.exe.config"
Type: files; Name: "{localappdata}\Programs\Easy Tape Capture\README.md"
Type: files; Name: "{localappdata}\Programs\Easy Tape Capture\unins000.*"
Type: dirifempty; Name: "{localappdata}\Programs\Easy Tape Capture"
Type: files; Name: "{userprograms}\Easy Tape Capture\Easy Tape Capture.lnk"
Type: dirifempty; Name: "{userprograms}\Easy Tape Capture"
Type: files; Name: "{userdesktop}\Easy Tape Capture.lnk"
[Files]
Source: "src\bin\Release\net35\VCGCapture.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "src\bin\Release\net35\VCGCapture.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "docs\how-vcg-capture-was-built.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "docs\clap-test-2.png"; DestDir: "{app}\docs"; Flags: ignoreversion
[Icons]
Name: "{group}\VCG Capture"; Filename: "{app}\VCGCapture.exe"
Name: "{userdesktop}\VCG Capture"; Filename: "{app}\VCGCapture.exe"
[Run]
Filename: "{app}\VCGCapture.exe"; Description: "Open VCG Capture"; Flags: nowait postinstall skipifsilent
