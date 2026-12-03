; ============================================================================
;  ScreenSplitter installer (Inno Setup 6)
;  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
;
;  Built by build\Build-All.ps1:
;    ISCC.exe /DStagingDir=<staging> /DOutputDir=<output> /DAppVersion=1.0.0 installer\ScreenSplitter.iss
;
;  Installs:
;    * application, Windows service "ScreenSplitter" (auto start, restart on failure)
;    * the IddCx virtual display driver (certificate import + root device)
;    * optional tray autostart (HKCU Run) - "Mit Windows starten"
;  Uninstall removes everything again (service, driver package, certificate, data on request).
; ============================================================================

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef StagingDir
  #define StagingDir "..\artifacts\staging"
#endif
#ifndef CertThumbprint
  #define CertThumbprint "0000000000000000000000000000000000000000"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "ScreenSplitter"
#define AppPublisher "ScreenSplitter contributors"
#define AppUrl "https://github.com/screensplitter/screensplitter"
#define ServiceName "ScreenSplitter"

[Setup]
AppId={{6F0B6A63-5353-4B2A-9D7E-53504C495454}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile={#StagingDir}\LICENSE.txt
OutputDir={#OutputDir}
OutputBaseFilename=ScreenSplitter-Setup-{#AppVersion}
SetupIconFile={#StagingDir}\ScreenSplitter.ico
UninstallDisplayIcon={app}\ScreenSplitter.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1903 (IddCx 1.4 / UMDF 2.25) or newer
MinVersion=10.0.18362
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription={#AppName} Setup

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
de.AutostartTask=Mit Windows starten (zuletzt verwendetes Layout automatisch aktivieren)
en.AutostartTask=Start with Windows (automatically activate the last layout)
de.DesktopIconTask=Desktop-Verknüpfung erstellen
en.DesktopIconTask=Create a desktop shortcut
de.InstallingDriver=Virtueller Anzeigetreiber wird installiert...
en.InstallingDriver=Installing the virtual display driver...
de.InstallingService=Dienst wird eingerichtet...
en.InstallingService=Setting up the service...
de.DriverFailed=Der virtuelle Anzeigetreiber konnte nicht installiert werden (Code %1).%n%nWindows akzeptiert die Treibersignatur auf diesem System nicht. Abhilfe: Testsignatur-Modus aktivieren (Secure Boot muss im BIOS deaktiviert sein; halte bei BitLocker deinen Wiederherstellungsschlüssel bereit).%n%nSoll der Testsignatur-Modus jetzt aktiviert werden? Danach ist ein Neustart nötig, anschließend das Setup erneut ausführen.
en.DriverFailed=The virtual display driver could not be installed (code %1).%n%nWindows does not accept the driver signature on this system. Remedy: enable test signing mode (Secure Boot must be disabled in the BIOS; if BitLocker is on, keep your recovery key at hand).%n%nEnable test signing now? A reboot is required, then run the setup again.
de.TestSigningOn=Testsignatur-Modus aktiviert. Bitte den PC neu starten und das Setup erneut ausführen.
en.TestSigningOn=Test signing enabled. Please restart the PC and run the setup again.
de.TestSigningFailed=Testsignatur-Modus konnte nicht aktiviert werden (ist Secure Boot noch aktiv?).
en.TestSigningFailed=Test signing could not be enabled (is Secure Boot still enabled?).
de.RebootNeeded=Für die Treiberinstallation ist ein Neustart erforderlich.
en.RebootNeeded=A reboot is required to complete the driver installation.
de.RemoveData=Sollen auch die gespeicherten Layouts und Einstellungen gelöscht werden?
en.RemoveData=Do you also want to delete the saved layouts and settings?
de.LaunchApp=ScreenSplitter starten
en.LaunchApp=Launch ScreenSplitter

[Tasks]
Name: "autostart"; Description: "{cm:AutostartTask}"
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; Flags: unchecked

[Files]
Source: "{#StagingDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\ScreenSplitter.exe"
Name: "{group}\{#AppName} Bedienungsanleitung"; Filename: "{app}\docs\USAGE.md"
Name: "{group}\{#AppName} deinstallieren"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\ScreenSplitter.exe"; Tasks: desktopicon

[Registry]
; Tray icon after logon (the layout itself is restored by the service before logon)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ScreenSplitter"; \
  ValueData: """{app}\ScreenSplitter.exe"" --tray"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\ScreenSplitter.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM ScreenSplitter.exe"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{sys}\sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopService"
Filename: "{sys}\timeout.exe"; Parameters: "/t 4 /nobreak"; Flags: runhidden waituntilterminated; RunOnceId: "WaitService"
Filename: "{sys}\sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteService"
Filename: "{app}\sstool.exe"; Parameters: "uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveDriver"
Filename: "{sys}\certutil.exe"; Parameters: "-delstore Root ""ScreenSplitter Driver Signing"""; Flags: runhidden waituntilterminated; RunOnceId: "DelCertRoot"
Filename: "{sys}\certutil.exe"; Parameters: "-delstore TrustedPublisher ""ScreenSplitter Driver Signing"""; Flags: runhidden waituntilterminated; RunOnceId: "DelCertPub"

[Code]
var
  NeedsReboot: Boolean;

function Exec2(const FileName, Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log(Format('Exec %s %s -> %d', [FileName, Params, Code]));
  Result := Code;
end;

// Stop a running instance before files are replaced (upgrade).
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Exec2(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ScreenSplitter.exe');
  Exec2(ExpandConstant('{sys}\sc.exe'), 'stop {#ServiceName}');
  Sleep(3000);
  Exec2(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ScreenSplitterCompositor.exe');
  Result := '';
end;

procedure WriteInitialSettings();
var
  Dir, FileName, Json: String;
begin
  Dir := ExpandConstant('{commonappdata}\ScreenSplitter');
  FileName := Dir + '\settings.json';
  if FileExists(FileName) then exit;
  ForceDirectories(Dir);
  if WizardIsTaskSelected('autostart') then
    Json := '{ "startWithWindows": true, "layoutActive": false, "gridSize": 40 }'
  else
    Json := '{ "startWithWindows": false, "layoutActive": false, "gridSize": 40 }';
  SaveStringToFile(FileName, Json, False);
end;

// True if the driver certificate (thumbprint from the build) is in LocalMachine\<Store>.
function CertPresent(const Store: String): Boolean;
begin
  Result := Exec2(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "if (Test-Path ''Cert:\LocalMachine\' + Store + '\{#CertThumbprint}'') { exit 0 } else { exit 1 }"') = 0;
end;

// Imports the certificate only where it is missing. /NOCERT skips the import
// completely (for environments that distribute the certificate by policy).
procedure ImportCertificate();
var
  Cer: String;
begin
  if ExpandConstant('{param:NOCERT|0}') <> '0' then
  begin
    Log('Certificate import skipped (/NOCERT)');
    exit;
  end;
  Cer := ExpandConstant('{app}\Driver\ScreenSplitter.cer');
  if not CertPresent('Root') then
    Exec2(ExpandConstant('{sys}\certutil.exe'), '-f -addstore Root "' + Cer + '"');
  if not CertPresent('TrustedPublisher') then
    Exec2(ExpandConstant('{sys}\certutil.exe'), '-f -addstore TrustedPublisher "' + Cer + '"');
end;

procedure InstallDriver();
var
  Code: Integer;
begin
  WizardForm.StatusLabel.Caption := CustomMessage('InstallingDriver');
  ImportCertificate();

  Code := Exec2(ExpandConstant('{app}\sstool.exe'), 'install "' + ExpandConstant('{app}\Driver\ScreenSplitterIdd.inf') + '"');
  if Code = 3 then
    NeedsReboot := True
  else if Code <> 0 then
  begin
    if WizardSilent() then exit;
    if MsgBox(FmtMessage(CustomMessage('DriverFailed'), [IntToStr(Code)]), mbError, MB_YESNO) = IDYES then
    begin
      if Exec2(ExpandConstant('{sys}\bcdedit.exe'), '/set testsigning on') = 0 then
      begin
        MsgBox(CustomMessage('TestSigningOn'), mbInformation, MB_OK);
        NeedsReboot := True;
      end
      else
        MsgBox(CustomMessage('TestSigningFailed'), mbError, MB_OK);
    end;
  end;
end;

procedure InstallService();
var
  Exe: String;
begin
  WizardForm.StatusLabel.Caption := CustomMessage('InstallingService');
  Exe := ExpandConstant('{app}\ScreenSplitter.Service.exe');
  // Recreate to update the binary path on upgrades.
  Exec2(ExpandConstant('{sys}\sc.exe'), 'delete {#ServiceName}');
  Sleep(1000);
  Exec2(ExpandConstant('{sys}\sc.exe'), 'create {#ServiceName} binPath= "\"' + Exe + '\"" start= auto DisplayName= "ScreenSplitter"');
  Exec2(ExpandConstant('{sys}\sc.exe'), 'description {#ServiceName} "Virtuelle Monitore auf einem physischen Bildschirm (ScreenSplitter)"');
  Exec2(ExpandConstant('{sys}\sc.exe'), 'failure {#ServiceName} reset= 86400 actions= restart/5000/restart/10000/restart/30000');
  Exec2(ExpandConstant('{sys}\sc.exe'), 'start {#ServiceName}');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    WriteInitialSettings();
    InstallDriver();
    InstallService();
  end;
end;

function NeedRestart(): Boolean;
begin
  Result := NeedsReboot;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if not UninstallSilent() then
      if MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO) = IDYES then
        DelTree(ExpandConstant('{commonappdata}\ScreenSplitter'), True, True, True);
  end;
end;
