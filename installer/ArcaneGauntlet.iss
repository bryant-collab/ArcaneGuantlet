; Inno Setup 7.1.1 Script for Arcane Gauntlet (Windows x64)
; Build with:
;   "C:\Program Files\Inno Setup 7\ISCC.exe" installer\ArcaneGauntlet.iss

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0"
#endif

#define MyAppName "Arcane Gauntlet"
#define MyAppPublisher "Bryant Hansen"
#define MyAppURL "https://github.com/bryant-collab/ArcaneGuantlet"
#define MyAppExeName "ArcaneGauntlet.exe"
#define MyAppIconPath "..\assets\icons\ArcaneGauntlet.ico"
#define MyBuildDir "..\build\windows"

[Setup]
; Unique AppId for Arcane Gauntlet (do not change across versions)
AppId={{8F3B9C12-4D7E-4A61-9B2A-6E1F4C8D0A37}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
; Allow per-user install without admin rights, or system-wide install via dialog
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; Require 64-bit Windows 10 or later
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Output location and filename
OutputDir=..\dist
OutputBaseFilename=ArcaneGauntlet-Setup-{#MyAppVersion}-win64
; Installer and Uninstaller icon
SetupIconFile={#MyAppIconPath}
UninstallDisplayIcon={app}\ArcaneGauntlet.ico
UninstallDisplayName={#MyAppName}
; Compression
Compression=lzma2/max
SolidCompression=yes
; Modern Inno Setup 7 wizard appearance
WizardStyle=modern dynamic
DisableProgramGroupPage=auto
CloseApplications=yes
RestartApplications=no
; Version info on the Setup executable
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} Windows Installer

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Main game executable and resource pack
Source: "{#MyBuildDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyBuildDir}\ArcaneGauntlet.pck"; DestDir: "{app}"; Flags: ignoreversion
; Self-contained .NET 8 runtime & C# game assemblies
Source: "{#MyBuildDir}\data_ArcaneGuantlet_windows_x86_64\*"; DestDir: "{app}\data_ArcaneGuantlet_windows_x86_64"; Flags: ignoreversion recursesubdirs createallsubdirs
; Application icon (used for shortcuts and Add/Remove Programs uninstaller entry)
Source: "{#MyAppIconPath}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ArcaneGauntlet.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"; IconFilename: "{app}\ArcaneGauntlet.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ArcaneGauntlet.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  PrereqPage: TWizardPage;
  VulkanDetected: Boolean;

function HasVulkanRuntime(): Boolean;
begin
  Result := FileExists(ExpandConstant('{sys}\vulkan-1.dll'));
end;

procedure OpenUrl(const Url: String);
var
  ErrorCode: Integer;
begin
  ShellExec('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;

procedure NvidiaLinkClick(Sender: TObject);
begin
  OpenUrl('https://www.nvidia.com/drivers');
end;

procedure AmdLinkClick(Sender: TObject);
begin
  OpenUrl('https://www.amd.com/en/support');
end;

procedure IntelLinkClick(Sender: TObject);
begin
  OpenUrl('https://www.intel.com/content/www/us/en/download-center/home.html');
end;

procedure CreateLinkLabel(Parent: TWinControl; CaptionText: String; TopPos, LeftPos: Integer; OnClickHandler: TNotifyEvent);
var
  Lbl: TNewStaticText;
begin
  Lbl := TNewStaticText.Create(Parent);
  Lbl.Parent := Parent;
  Lbl.Caption := CaptionText;
  Lbl.Left := LeftPos;
  Lbl.Top := TopPos;
  Lbl.Font.Style := [fsUnderline];
  Lbl.Font.Color := clHighlight;
  Lbl.Cursor := crHand;
  Lbl.OnClick := OnClickHandler;
end;

procedure InitializeWizard();
var
  IntroLabel: TNewStaticText;
  StatusMemo: TNewMemo;
  GuideLabel: TNewStaticText;
  StatusText: String;
  TopOffset: Integer;
begin
  VulkanDetected := HasVulkanRuntime();

  PrereqPage := CreateCustomPage(
    wpWelcome,
    'System Requirements & Prerequisites',
    'Checking your system before installing {#MyAppName}.'
  );

  IntroLabel := TNewStaticText.Create(PrereqPage);
  IntroLabel.Parent := PrereqPage.Surface;
  IntroLabel.Left := 0;
  IntroLabel.Top := 0;
  IntroLabel.Width := PrereqPage.SurfaceWidth;
  IntroLabel.WordWrap := True;
  if VulkanDetected then
    IntroLabel.Caption := 'Your system meets all requirements to run {#MyAppName}. Click Next to continue.'
  else
    IntroLabel.Caption := 'One optional/required graphics prerequisite was not detected. See the instructions below before launching the game.';

  StatusText :=
    '[OK] 64-bit Windows 10 / 11' + #13#10 +
    '       Supported operating system detected.' + #13#10 + #13#10 +
    '[OK] .NET 8 Runtime (Self-Contained)' + #13#10 +
    '       Included with {#MyAppName} — no separate .NET download required.' + #13#10 + #13#10;

  if VulkanDetected then
    StatusText := StatusText +
      '[OK] Vulkan Graphics Runtime (vulkan-1.dll)' + #13#10 +
      '       Detected on this PC (required by the 3D Forward+ renderer).'
  else
    StatusText := StatusText +
      '[ACTION NEEDED] Vulkan Graphics Runtime (vulkan-1.dll) NOT FOUND' + #13#10 +
      '       {#MyAppName} uses a Vulkan 1.0+ 3D renderer.' + #13#10 +
      '       To install Vulkan support, update your graphics driver from' + #13#10 +
      '       your GPU vendor using the links below, then restart your PC.' + #13#10 +
      '       You may still finish installing the game now.';

  StatusMemo := TNewMemo.Create(PrereqPage);
  StatusMemo.Parent := PrereqPage.Surface;
  StatusMemo.Left := 0;
  StatusMemo.Top := IntroLabel.Top + IntroLabel.Height + ScaleY(12);
  StatusMemo.Width := PrereqPage.SurfaceWidth;
  StatusMemo.Height := ScaleY(145);
  StatusMemo.ReadOnly := True;
  StatusMemo.ScrollBars := ssVertical;
  StatusMemo.Text := StatusText;

  TopOffset := StatusMemo.Top + StatusMemo.Height + ScaleY(12);

  GuideLabel := TNewStaticText.Create(PrereqPage);
  GuideLabel.Parent := PrereqPage.Surface;
  GuideLabel.Left := 0;
  GuideLabel.Top := TopOffset;
  GuideLabel.Width := PrereqPage.SurfaceWidth;
  GuideLabel.WordWrap := True;
  GuideLabel.Caption := 'GPU Driver Download Pages (if you need to install or update Vulkan drivers):';

  TopOffset := GuideLabel.Top + GuideLabel.Height + ScaleY(6);
  CreateLinkLabel(PrereqPage.Surface, 'NVIDIA Drivers (nvidia.com/drivers)', TopOffset, ScaleX(8), @NvidiaLinkClick);
  CreateLinkLabel(PrereqPage.Surface, 'AMD Drivers (amd.com/en/support)', TopOffset + ScaleY(18), ScaleX(8), @AmdLinkClick);
  CreateLinkLabel(PrereqPage.Surface, 'Intel Drivers (intel.com/download-center)', TopOffset + ScaleY(36), ScaleX(8), @IntelLinkClick);
end;
