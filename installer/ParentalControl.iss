; ParentalControl Inno Setup Installer
; Requires Inno Setup 6.3+ (https://jrsoftware.org/isdownload.php)

#define MyAppName      "Parental Control"
; build.ps1 passes /DPublishRoot=<publish>, which holds the x64 and x86 builds.
#ifndef PublishRoot
  #define PublishRoot "..\publish"
#endif

; build.ps1 passes /DMyAppVersion=<version>.
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "ParentalControl"
#define MyAppExeName   "ParentalControl.Admin.exe"
#define ServiceExeName "ParentalControl.Service.exe"
#define ServiceName    "ParentalControl.Service"

[Setup]
AppId={{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={commonpf}\ParentalControl
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputDir=Output
Compression=lzma2
SolidCompression=yes
; Universal: runs on any Windows (64-bit, 32-bit, ARM64). Where x64 programs run (64-bit Windows,
; ARM64 Windows 11) it installs in 64-bit mode with the x64 build; elsewhere (32-bit Windows,
; ARM64 Windows 10) with the x86 build. See [Files].
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=ParentalControlSetup
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\admin\{#MyAppExeName}
SetupIconFile=..\icon.ico
CloseApplications=force
LicenseFile=license.txt
; Shortcuts go only to the admin who runs the installer (see [Icons]); that's intended.
UsedUserAreasWarning=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; Service files
Source: "{#PublishRoot}\x64\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: Is64BitInstallMode
Source: "{#PublishRoot}\x86\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: not Is64BitInstallMode

; Master code: only in installers built with one (build.ps1 passes /DMasterCodeHashFile). GitHub releases
; don't have it and leave an existing master.hash alone, so updating a PC keeps its master code.
#ifdef MasterCodeHashFile
Source: "{#MasterCodeHashFile}"; DestDir: "{commonappdata}\ParentalControl"; DestName: "master.hash"; Flags: ignoreversion
#endif

; Admin app files
Source: "{#PublishRoot}\x64\admin\*"; DestDir: "{app}\admin"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: Is64BitInstallMode
Source: "{#PublishRoot}\x86\admin\*"; DestDir: "{app}\admin"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: not Is64BitInstallMode

[InstallDelete]
; Earlier versions put shortcuts on the all-users desktop and Start menu, so kids' accounts showed them.
Type: files; Name: "{commondesktop}\{#MyAppName}.lnk"
Type: files; Name: "{commonprograms}\{#MyAppName}\{#MyAppName}.lnk"
Type: dirifempty; Name: "{commonprograms}\{#MyAppName}"

[Icons]
; Shortcuts only for the admin running the installer, not for every account, so kids don't see the app.
; Silent installs (auto-updates run as SYSTEM) create none.
Name: "{userprograms}\{#MyAppName}"; Filename: "{app}\admin\{#MyAppExeName}"; \
    IconFilename: "{app}\admin\{#MyAppExeName}"; Comment: "Launch Parental Control Admin"; Check: not WizardSilent
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\admin\{#MyAppExeName}"; \
    IconFilename: "{app}\admin\{#MyAppExeName}"; Comment: "Launch Parental Control Admin"; Check: not WizardSilent

[Registry]
; Start the service in Safe Mode too. There it only restarts the PC if a restricted user signs in.
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Control\SafeBoot\Minimal\ParentalControl.Service"; ValueType: string; ValueName: ""; ValueData: "Service"; Flags: uninsdeletekey
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Control\SafeBoot\Network\ParentalControl.Service"; ValueType: string; ValueName: ""; ValueData: "Service"; Flags: uninsdeletekey

[Run]
Filename: "{app}\admin\{#MyAppExeName}"; Description: "Launch Parental Control"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
; Close our windows (Admin UI, popups) in every session so their files aren't locked
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM ParentalControl.Admin.exe /IM ParentalControl.Prompt.exe"; \
    RunOnceId: "CloseApps"; Flags: runhidden waituntilterminated
; Stop and delete the service before files are removed
Filename: "sc"; Parameters: "stop {#ServiceName}"; \
    RunOnceId: "StopService"; Flags: runhidden waituntilterminated
Filename: "sc"; Parameters: "delete {#ServiceName}"; \
    RunOnceId: "DeleteService"; Flags: runhidden waituntilterminated

[UninstallDelete]
; Remove desktop shortcut
Type: files; Name: "{commondesktop}\{#MyAppName}.lnk"
; Remove ProgramData folder on uninstall (logs, database)
Type: filesandordirs; Name: "C:\ProgramData\ParentalControl"
; Remove entire install directory (Program Files\ParentalControl)
Type: filesandordirs; Name: "{app}"

[Code]
var
    InstallFinished: Boolean;      // files copied and service configured
    ServiceStoppedBySetup: Boolean;

function RunHidden(const FileName, Params: String): Integer;
var
    ResultCode: Integer;
begin
    if Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        Result := ResultCode
    else
        Result := -1;
    Log(Format('%s %s -> %d', [FileName, Params, Result]));
end;

function ServiceExists(): Boolean;
begin
    Result := RunHidden(ExpandConstant('{sys}\sc.exe'), 'query {#ServiceName}') = 0;
end;

// Closes Parental Control's own windows (Admin UI, popups, update notice) in every session. Windows
// can't close them for a silent update running as SYSTEM ("session mismatch"), and one left open keeps
// files locked, which made an update roll back.
procedure CloseOurPrograms();
begin
    RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ParentalControl.Admin.exe /IM ParentalControl.Prompt.exe');
end;

// The data folder (database, password hash, master code hash): SYSTEM and Administrators only.
// The service creates it that way; setup may create it first (master.hash), so it's set here too.
procedure ProtectDataFolder();
var
    Dir: String;
begin
    Dir := ExpandConstant('{commonappdata}\ParentalControl');
    ForceDirectories(Dir);
    RunHidden(ExpandConstant('{sys}\icacls.exe'),
        '"' + Dir + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F');
end;

procedure SetFailureActions();
begin
    // Restart on failure (10s, 30s, 60s)
    RunHidden(ExpandConstant('{sys}\sc.exe'),
        'failure {#ServiceName} reset= 86400 actions= restart/10000/restart/30000/restart/60000');
end;

procedure StopService();
begin
    // No automatic restart while files are being replaced; set again afterwards.
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'failure {#ServiceName} reset= 0 actions= ""');
    RunHidden(ExpandConstant('{sys}\net.exe'), 'stop {#ServiceName}');   // waits until it has stopped
    RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#ServiceExeName}');  // only if it hung
    Sleep(1000);
end;

// Updates keep the existing service (only its settings are refreshed); a fresh install creates it.
procedure ConfigureService();
var
    BinPath: String;
begin
    BinPath := ExpandConstant('"{app}\service\{#ServiceExeName}"');
    if ServiceExists() then
        RunHidden(ExpandConstant('{sys}\sc.exe'), ExpandConstant('config {#ServiceName}')
            + ' binPath= ' + BinPath + ' start= auto obj= LocalSystem DisplayName= "Parental Control Service"')
    else
        RunHidden(ExpandConstant('{sys}\sc.exe'), ExpandConstant('create {#ServiceName}')
            + ' binPath= ' + BinPath + ' start= auto obj= LocalSystem DisplayName= "Parental Control Service"');

    RunHidden(ExpandConstant('{sys}\sc.exe'), ExpandConstant('description {#ServiceName}')
        + ' "Monitors and enforces parental control time limits."');
    SetFailureActions();
end;

procedure StartService(ShowError: Boolean);
var
    Retries, Code: Integer;
    Started: Boolean;
begin
    Started := False;
    Sleep(1000);  // let SCM settle

    for Retries := 1 to 3 do
    begin
        Code := RunHidden(ExpandConstant('{sys}\sc.exe'), 'start {#ServiceName}');
        if (Code = 0) or (Code = 1056) then  // 1056 = already running
        begin
            Started := True;
            Break;
        end;
        if Retries < 3 then
            Sleep(1000 + Retries * 1000);  // 2s, 3s
    end;

    if (not Started) and ShowError then
        MsgBox('The Parental Control service could not be started automatically. '
               + 'It will start after the next reboot, or you can start it manually '
               + 'from the Services console (services.msc).',
               mbInformation, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
    if CurStep = ssInstall then
    begin
        // Before files are copied: protect the data folder, close our windows and stop the service.
        ProtectDataFolder();
        CloseOurPrograms();
        if ServiceExists() then
        begin
            StopService();
            ServiceStoppedBySetup := True;
        end;
        CloseOurPrograms();  // in case the service opened a popup just before it stopped
    end
    else if CurStep = ssPostInstall then
    begin
        ConfigureService();
        StartService(True);
        InstallFinished := True;
    end;
end;

// Safety net: if setup stopped the service and then failed or was cancelled, start the service again,
// so a failed update never leaves the PC unprotected.
procedure DeinitializeSetup();
begin
    if ServiceStoppedBySetup and (not InstallFinished) then
    begin
        Log('Setup did not finish: starting the existing service again.');
        if ServiceExists() then
        begin
            SetFailureActions();
            StartService(False);
        end;
    end;
end;
