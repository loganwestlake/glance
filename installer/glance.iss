; Glance installer (Inno Setup 6). Built by .github/workflows/build.yml:
;   iscc /DAppVersion=1.0.0 installer\glance.iss
; Expects: publish\service, publish\tray, models\*.onnx and the Release credential provider DLL.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define ProviderClsid "{{8E3F2A61-5C7B-4D1E-9A0F-3B6C2D4E5F71}"
#define ProviderClsidPlain "{8E3F2A61-5C7B-4D1E-9A0F-3B6C2D4E5F71}"

[Setup]
AppId={{C7A1D3E5-2B4F-4A6C-8E0D-1F3B5D7E9A20}
AppName=Glance
AppVersion={#AppVersion}
AppPublisher=Glance
AppComments=Face unlock for Windows with an ordinary webcam.
DefaultDirName={autopf}\Glance
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
OutputDir=..\out
OutputBaseFilename=GlanceSetup
SetupIconFile=glance.ico
UninstallDisplayIcon={app}\GlanceTray.exe
UninstallDisplayName=Glance
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
LicenseFile=..\THIRD-PARTY-NOTICES.txt

[Messages]
WelcomeLabel2=This will install Glance, face unlock for your PC's webcam.%n%nYour normal PIN and password sign-in stay available at all times.

[Files]
Source: "..\publish\service\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\publish\tray\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\models\*.onnx"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
; LogonUI may have the provider loaded during an upgrade: replace it at restart if it's in use.
Source: "..\src\GlanceCredentialProvider\bin\Release\GlanceCredentialProvider.dll"; DestDir: "{sys}"; Flags: ignoreversion restartreplace uninsrestartdelete 64bit

[Registry]
; Credential provider registration (removed again first thing on uninstall, see [UninstallRun]).
Root: HKLM64; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{#ProviderClsid}"; ValueType: string; ValueName: ""; ValueData: "Glance"; Flags: uninsdeletekey
Root: HKCR64; Subkey: "CLSID\{#ProviderClsid}"; ValueType: string; ValueName: ""; ValueData: "Glance"; Flags: uninsdeletekey
Root: HKCR64; Subkey: "CLSID\{#ProviderClsid}\InprocServer32"; ValueType: string; ValueName: ""; ValueData: "GlanceCredentialProvider.dll"
Root: HKCR64; Subkey: "CLSID\{#ProviderClsid}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"
; The tray app adds itself to startup on first run; remove that on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Glance"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Glance"; Flags: uninsdeletekey dontcreatekey

[Run]
Filename: "{app}\GlanceTray.exe"; Parameters: "--setup"; Description: "Set up Glance now"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
; Order matters: take Glance off the lock screen before anything else.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{#ProviderClsidPlain}"" /f"; Flags: runhidden; RunOnceId: "RemoveProvider"
Filename: "{sys}\taskkill.exe"; Parameters: "/IM GlanceTray.exe /F"; Flags: runhidden; RunOnceId: "StopTray"
Filename: "{sys}\sc.exe"; Parameters: "stop GlanceService"; Flags: runhidden; RunOnceId: "StopService"
Filename: "{sys}\timeout.exe"; Parameters: "/t 2 /nobreak"; Flags: runhidden; RunOnceId: "WaitService"
Filename: "{sys}\sc.exe"; Parameters: "delete GlanceService"; Flags: runhidden; RunOnceId: "DeleteService"
Filename: "{app}\GlanceService.exe"; Parameters: "--wipe"; Flags: runhidden; RunOnceId: "WipeData"

[Code]
function Sc(const Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  // Upgrading: stop the running pieces so their files can be replaced.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM GlanceTray.exe /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sc('stop GlanceService');
  Sleep(1500);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Bin: String;
begin
  if CurStep = ssPostInstall then
  begin
    // binPath= "\"C:\Program Files\Glance\GlanceService.exe\"" : the inner quotes stop Windows from
    // trying C:\Program.exe (unquoted service path).
    Bin := '"\"' + ExpandConstant('{app}\GlanceService.exe') + '\""';
    if Sc('create GlanceService binPath= ' + Bin + ' start= auto obj= LocalSystem DisplayName= "Glance Face Unlock"') <> 0 then
      Sc('config GlanceService binPath= ' + Bin + ' start= auto');
    Sc('description GlanceService "Matches your face for the Glance lock screen sign-in option. Face data never leaves this PC."');
    Sc('failure GlanceService reset= 86400 actions= restart/5000/restart/5000/restart/30000');
    Sc('start GlanceService');
  end;
end;
