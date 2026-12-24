; Inno Setup script for Smart Fn Keys.
; Build it through installer\build.ps1 — the script publishes the app first and
; this file reads the version straight out of the published executable.

#define PublishDir "..\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
#define AppExe PublishDir + "\SmartFnKeys.exe"

#if !FileExists(AddBackslash(SourcePath) + AppExe)
  #error Publish output not found. Run installer\build.ps1 instead of compiling this file directly.
#endif

#define AppVersion GetVersionNumbersString(AddBackslash(SourcePath) + AppExe)

[Setup]
AppId={{8F3C1A27-5B4E-4D1A-9E62-7C0B5A9D4E11}
AppName=Smart Fn Keys
AppVersion={#AppVersion}
AppVerName=Smart Fn Keys {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=Igor Zviagintsev
AppPublisherURL=https://inoy.dev
AppSupportURL=https://inoy.dev
DefaultDirName={autopf}\Smart Fn Keys
DefaultGroupName=Smart Fn Keys
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\SmartFnKeys.exe
SetupIconFile=..\Assets\SmartFn.ico
OutputDir=..\dist
OutputBaseFilename=SmartFnKeys-{#AppVersion}-setup
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

; Program Files needs elevation; the app itself runs as a normal user.
PrivilegesRequired=admin

; ISCC warns about any HKCU use under administrative install mode. The only one
; left is the deliberate cleanup of the pre-26.12 autostart value in [Registry];
; everything that must survive goes to HKA. Without this the build is never warning-free,
; and a warning nobody can fix is a warning nobody reads.
UsedUserAreasWarning=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

; The app sits in the tray for days, so an upgrade almost always finds it running.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Start Smart Fn Keys when I sign in to Windows"; GroupDescription: "Startup"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.xml"

[Icons]
Name: "{group}\Smart Fn Keys"; Filename: "{app}\SmartFnKeys.exe"
Name: "{group}\Uninstall Smart Fn Keys"; Filename: "{uninstallexe}"

[Registry]
; Run key instead of a Startup shortcut: the installer owns it, so it cannot
; survive an uninstall and keep pointing at a build that no longer exists.
;
; HKA, not HKCU. Setup is elevated, so if a standard user starts it and types an
; admin's password, HKCU is that admin's hive — autostart would be set up for an
; account nobody signs in with. HKA resolves to HKLM in administrative install
; mode and to HKCU otherwise, so the value always lands where it works.
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "Smart Fn Keys"; ValueData: """{app}\SmartFnKeys.exe"""; \
    Flags: uninsdeletevalue; Tasks: autostart

; And the matching removal when the task is unticked. On an upgrade the task starts
; unticked, so without this line a previous install's value survived and the app kept
; starting at sign-in even though the user had just said it should not.
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueName: "Smart Fn Keys"; ValueType: none; Flags: deletevalue; Tasks: not autostart

; Installs up to 26.12 wrote this value to HKCU. The app has no single-instance
; guard, so leaving it next to the new HKLM one would start two copies at sign-in,
; both hooking Fn. Only reachable when the installing account is the user's own —
; from another admin's session that hive is simply not there to clean.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueName: "Smart Fn Keys"; ValueType: none; Flags: deletevalue; \
    Check: IsAdminInstallMode

[Run]
Filename: "{app}\SmartFnKeys.exe"; Description: "Launch Smart Fn Keys"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
const
  DotNetUrl = 'https://aka.ms/dotnet/10.0/dotnet-runtime-win-x64.exe';
  DotNetFile = 'dotnet-runtime-win-x64.exe';
  WinAppSdkUrl = 'https://aka.ms/windowsappsdk/2.0/latest/windowsappruntimeinstall-x64.exe';
  WinAppSdkFile = 'WindowsAppRuntimeInstall-x64.exe';

var
  DownloadPage: TDownloadWizardPage;

function PathPatternExists(const Pattern: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant(Pattern), FindRec);
  if Result then
    FindClose(FindRec);
end;

{ SmartFnKeys.runtimeconfig.json asks for Microsoft.NETCore.App 10.0.0, and patch
  roll-forward picks up any 10.0.x that is already there. The Desktop Runtime
  installs this folder too, so it satisfies the check as well. }
function DotNetRuntimeMissing: Boolean;
begin
  Result := not PathPatternExists('{commonpf64}\dotnet\shared\Microsoft.NETCore.App\10.*');
end;

{ The unpackaged app is bootstrapped into the Windows App SDK 2.x framework
  package, which lands in WindowsApps under a versioned, architecture-tagged name. }
function WindowsAppSdkMissing: Boolean;
begin
  Result := not PathPatternExists('{commonpf64}\WindowsApps\Microsoft.WindowsAppRuntime.2_*_x64__8wekyb3d8bbwe');
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> wpReady then
    Exit;
  if not (DotNetRuntimeMissing or WindowsAppSdkMissing) then
    Exit;

  DownloadPage.Clear;
  if DotNetRuntimeMissing then
    DownloadPage.Add(DotNetUrl, DotNetFile, '');
  if WindowsAppSdkMissing then
    DownloadPage.Add(WinAppSdkUrl, WinAppSdkFile, '');

  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if not DownloadPage.AbortedByUser then
        SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

{ A silent install (/SILENT, /VERYSILENT) never reaches wpReady, so NextButtonClick
  is not called and nothing is downloaded — yet PrepareToInstall still ran the file
  from the temp folder and failed with a misleading "Could not start the .NET 10 Runtime
  installer". Downloading here as well makes the unattended path work.
  Returns '' on success, otherwise the message shown to the user. }
function EnsureDownloaded(const Url, FileName: String): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{tmp}\' + FileName)) then
    Exit;
  try
    DownloadTemporaryFile(Url, FileName, '', @OnDownloadProgress);
  except
    Result := Format('Could not download %s: %s', [FileName, GetExceptionMessage]);
  end;
end;

{ The download URLs are aka.ms redirects to "latest", so a pinned SHA-256 is not an
  option and DownloadPage.Add is given an empty hash. These files are then executed
  elevated, so verify what we are about to run: Authenticode status Valid and a
  Microsoft signer. Returns '' when the file is trustworthy. }
function VerifySignature(const FileName, Title: String): String;
var
  FullPath: String;
  Command: String;
  ResultCode: Integer;
begin
  Result := '';
  FullPath := ExpandConstant('{tmp}\' + FileName);
  Command :=
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' +
    '$s = Get-AuthenticodeSignature -LiteralPath ''' + FullPath + '''; ' +
    'if ($s.Status -ne ''Valid'') { exit 1 }; ' +
    'if ($s.SignerCertificate.Subject -notlike ''*O=Microsoft Corporation*'') { exit 2 }; ' +
    'exit 0"';

  if not Exec('powershell.exe', Command, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := Format('Could not check the signature of the %s installer: %s', [Title,
      SysErrorMessage(ResultCode)]);
    Exit;
  end;

  if ResultCode <> 0 then
    Result := Format('The downloaded %s installer is not validly signed by Microsoft'
      + ' and was not run. Download it from microsoft.com and install it by hand.', [Title]);
end;

{ Returns '' on success, otherwise the message shown to the user. }
function RunPrerequisite(const Url, FileName, Params, Title: String; var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := EnsureDownloaded(Url, FileName);
  if Result <> '' then
    Exit;

  Result := VerifySignature(FileName, Title);
  if Result <> '' then
    Exit;

  if not Exec(ExpandConstant('{tmp}\' + FileName), Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := Format('Could not start the %s installer: %s', [Title, SysErrorMessage(ResultCode)]);
    Exit;
  end;
  { 3010 means installed, reboot pending — not a failure. }
  if ResultCode = 3010 then
    NeedsRestart := True
  else if ResultCode <> 0 then
    Result := Format('%s installation failed with exit code %d.', [Title, ResultCode]);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if DotNetRuntimeMissing then
  begin
    Result := RunPrerequisite(DotNetUrl, DotNetFile, '/install /quiet /norestart', '.NET 10 Runtime', NeedsRestart);
    if Result <> '' then
      Exit;
  end;
  if WindowsAppSdkMissing then
    Result := RunPrerequisite(WinAppSdkUrl, WinAppSdkFile, '--quiet', 'Windows App Runtime 2.0', NeedsRestart);
end;
