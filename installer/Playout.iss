; Instalador de Playout para Windows 10/11 (64 bits)
; Compilar con: "C:\Users\Dororo\AppData\Local\Programs\Inno Setup 6\ISCC.exe" Playout.iss

#define AppName "Playout"
#define AppVersion "0.1.0"
#define AppPublisher "GalaxyATV"
#define AppExe "Playout.exe"

[Setup]
AppId={{9D3C6B2E-4A71-4C58-9E2B-7F1A5C8D3E10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\Playout
DefaultGroupName=Playout
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=Instalador-Playout-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
DisableDirPage=no
AllowNoIcons=yes
SetupLogging=yes

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un acceso directo en el escritorio"; GroupDescription: "Accesos directos:"
Name: "startup"; Description: "Abrir Playout al encender Windows (canal 24/7)"; GroupDescription: "Opciones:"; Flags: unchecked
Name: "modo247"; Description: "Activar modo 24/7 (reinicia Playout si se cierra)"; GroupDescription: "Opciones:"; Flags: unchecked

[Files]
Source: "..\dist\Playout-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Playout"; Filename: "{app}\{#AppExe}"
Name: "{group}\Desinstalar Playout"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Playout"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{group}\Activar modo 24-7"; Filename: "{app}\watchdog\Activar 24-7.cmd"
Name: "{group}\Quitar modo 24-7"; Filename: "{app}\watchdog\Quitar 24-7.cmd"
Name: "{group}\Guía 24-7"; Filename: "{app}\watchdog\LEEME-24-7.txt"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Playout"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir Playout ahora"; Flags: nowait postinstall skipifsilent
Filename: "powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File ""{app}\watchdog\Instalar-24-7.ps1"""; StatusMsg: "Activando modo 24/7..."; Flags: runhidden; Tasks: modo247

[UninstallDelete]
Type: filesandordirs; Name: "{app}\libvlc"
