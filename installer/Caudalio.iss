; Instalador de Caudalio (Inno Setup 6)
; Compilar con: ISCC.exe installer\Caudalio.iss /DMyAppVersion=1.0.1
; El ejecutable portable debe estar publicado antes en dist\Caudalio.exe.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.1"
#endif

#define MyAppName "Caudalio"
#define MyAppPublisher "Juan Marcos Bravo Medina (JMarc)"
#define MyAppURL "https://github.com/jmarc9901/caudalio"
#define MyAppExeName "Caudalio.exe"

[Setup]
AppId={{B7A0E3B2-5D1C-4E7A-9F42-6C8D1A2E3F40}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
AppCopyright=Copyright (c) 2026 Juan Marcos Bravo Medina (JMarc)
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Instalador de {#MyAppName}
VersionInfoCopyright=Copyright (c) 2026 Juan Marcos Bravo Medina (JMarc)
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=Caudalio-Setup-{#MyAppVersion}
SetupIconFile=..\src\Caudalio.App\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
InfoBeforeFile=..\dist\LEEME.txt

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Iniciar {#MyAppName} con Windows (tarea programada elevada)"; GroupDescription: "Inicio automático:"; Flags: unchecked

[Files]
Source: "..\dist\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\LEEME.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{#MyAppName} en GitHub"; Filename: "{#MyAppURL}"
Name: "{group}\Desinstalar {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{sys}\schtasks.exe"; Parameters: "/Create /TN Caudalio /TR ""{app}\{#MyAppExeName}"" /SC ONLOGON /RL HIGHEST /F"; Flags: runhidden; Tasks: startup; StatusMsg: "Registrando el inicio con Windows..."
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN Caudalio /F"; Flags: runhidden; RunOnceId: "EliminarTareaInicio"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
