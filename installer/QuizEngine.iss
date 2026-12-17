; QuizEngine Windows Installer (Inno Setup 6)
; Baut eine einzige QuizEngine-Setup.exe inkl. Self-Contained App, cloudflared Discord-Buzzer-Tunnel,
; Desktop-/Startmenü-Icons und automatischer .quiz/.qez-Dateiverknüpfung (ohne Admin-Zwang!).

#ifndef MyAppVersion
  #define MyAppVersion "2.0.0"
#endif

#ifndef SourcePublishDir
  #define SourcePublishDir "..\publish"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#ifndef BundleCloudflared
  #define BundleCloudflared "1"
#endif

#define MyAppName "QuizEngine"
#define MyAppPublisher "PanZuSama"
#define MyAppURL "https://github.com/PanZuSama/QuizEngine"
#define MyAppExeName "QuizEngine.exe"

[Setup]
; Feste AppId garantiert saubere In-Place-Updates für alle künftigen Versionen
AppId={{7E4A6F1C-8B92-4D3E-A5C1-93F21B08E6D4}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppCopyright=Copyright © 2026 PanZuSama (GNU GPL-3.0-or-later)
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright=Copyright © 2026 PanZuSama (GNU GPL-3.0-or-later)
VersionInfoVersion={#MyAppVersion}.0
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=QuizEngine-Setup
SetupIconFile=..\QuizEngine\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Standardmäßig admin-frei pro Benutzer (Benutzer kann im Dialog optional auch "Für alle Benutzer" wählen)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ChangesAssociations=yes
CloseApplications=yes
CloseApplicationsFilter=QuizEngine.exe,cloudflared.exe
RestartApplications=yes

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
german.AssocTask=.quiz und .qez Quiz-Dateien mit QuizEngine verknüpfen (Doppelklick im Explorer)
english.AssocTask=Associate .quiz and .qez quiz files with QuizEngine
german.DesktopTask=Desktop-Verknüpfung erstellen
english.DesktopTask=Create a desktop shortcut
german.AdditionalIcons=Zusätzliche Verknüpfungen & Systemintegration:
english.AdditionalIcons=Additional shortcuts and system integration:

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopTask}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "fileassoc"; Description: "{cm:AssocTask}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourcePublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
#if BundleCloudflared == "1"
Source: "{#SourcePublishDir}\cloudflared.exe"; DestDir: "{app}"; Flags: ignoreversion
#endif
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NOTICE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\QuizEngine deinstallieren"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; .quiz (Quiz-Projektdatei)
Root: HKA; Subkey: "Software\Classes\.quiz"; ValueType: string; ValueName: ""; ValueData: "QuizEngine.QuizProject.1"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizProject.1"; ValueType: string; ValueName: ""; ValueData: "QuizEngine Quiz-Projekt"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizProject.1\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizProject.1\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: fileassoc

; .qez (Portables Quiz-Paket inkl. Medien)
Root: HKA; Subkey: "Software\Classes\.qez"; ValueType: string; ValueName: ""; ValueData: "QuizEngine.QuizArchive.1"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizArchive.1"; ValueType: string; ValueName: ""; ValueData: "QuizEngine Portables Quiz-Paket"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizArchive.1\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\QuizEngine.QuizArchive.1\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: fileassoc

[Run]
; Normale interaktive Installation: Checkbox "QuizEngine starten"
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
; Stilles 1-Klick-Auto-Update aus der App heraus (/SILENT /CLOSEAPPLICATIONS /RELAUNCH=1)
Filename: "{app}\{#MyAppExeName}"; Flags: nowait skipifnotsilent; Check: ShouldRelaunchAfterSilentUpdate

[Code]
function ShouldRelaunchAfterSilentUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;
