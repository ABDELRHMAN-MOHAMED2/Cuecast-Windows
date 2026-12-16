#define Version "1.0.0"
#define Project "https://github.com/ABDELRHMAN-MOHAMED2/Cuecast-Windows"
#define MediaSource "https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-full_build.7z"
#define MediaHash "f0e46253c70dfe902bac915dfb4224f0cf1b7c6eeab9da2ccc9a5581f9a71b13"
#define EncoderHash "589e50b766d251afdf181dd664d40bd94407e200b019989fd7468c7d118a28d0"
#define ProbeHash "02264dfa4f56baaa31e443ece8aa16d397f6b008200e7fd184d22b9009e75fd3"

[Setup]
AppId={{9DF49070-3724-4B7A-93CE-678206289FE2}
AppName=Cuecast for Windows
AppVersion={#Version}
AppPublisher=ABDELRHMAN-MOHAMED2
AppPublisherURL={#Project}
AppSupportURL={#Project}/issues
AppUpdatesURL={#Project}/releases
VersionInfoVersion={#Version}.0
VersionInfoDescription=Cuecast for Windows Setup
DefaultDirName={localappdata}\Programs\Cuecast Windows
DefaultGroupName=Cuecast for Windows
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.22000
DisableDirPage=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
WizardStyle=modern
UninstallDisplayIcon={app}\App\Cuecast.exe
UninstallFilesDir={app}\Uninstall
SetupIconFile=..\src\Cuecast\cuecast.ico
OutputDir=..\artifacts\release
OutputBaseFilename=Setup
Compression=lzma2/fast
SolidCompression=yes
ArchiveExtraction=basic
CloseApplications=no
RestartApplications=no
AllowNoIcons=yes

[Messages]
WelcomeLabel2=Install Cuecast for Windows {#Version} for your user account.%n%nSetup includes .NET and downloads verified FFmpeg tools (about 161 MB). Microsoft WebView2 will be installed if needed. Please stay connected to the internet.%n%nBased on the original Cuecast for macOS by Mohammed Fathy (@SecFathy).

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\downloads\Webview2.exe"; Flags: dontcopy
Source: "..\artifacts\installer\payload\*"; DestDir: "{app}\App"; Flags: recursesubdirs ignoreversion
Source: "{code:MediaDir}\ffmpeg.exe"; DestDir: "{app}\App"; Flags: external ignoreversion; ExternalSize: 227823104; Hash: "{#EncoderHash}"
Source: "{code:MediaDir}\ffprobe.exe"; DestDir: "{app}\App"; Flags: external ignoreversion; ExternalSize: 227621376; Hash: "{#ProbeHash}"

[Icons]
Name: "{group}\Cuecast for Windows"; Filename: "{app}\App\Cuecast.exe"; WorkingDir: "{app}\App"
Name: "{userdesktop}\Cuecast for Windows"; Filename: "{app}\App\Cuecast.exe"; WorkingDir: "{app}\App"; Tasks: desktopicon

[Run]
Filename: "{app}\App\Cuecast.exe"; Description: "Launch Cuecast for Windows"; WorkingDir: "{app}\App"; Flags: postinstall nowait skipifsilent

[Code]
var
  DownloadPage: TDownloadWizardPage;
  ExtractPage: TExtractionWizardPage;
  MediaPath: String;

function MediaDir(Param: String): String;
begin
  Result := MediaPath;
end;

function HasWebView: Boolean;
var
  V: String;
  Key: String;
begin
  Key := 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result := RegQueryStringValue(HKLM32, Key, 'pv', V) and (V <> '') and (V <> '0.0.0.0');
  if not Result then
    Result := RegQueryStringValue(HKCU, Key, 'pv', V) and (V <> '') and (V <> '0.0.0.0');
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage('Getting the recording tools',
    'Downloading FFmpeg and checking its SHA-256 digest.', nil);
  ExtractPage := CreateExtractionPage('Preparing the recording tools',
    'Extracting FFmpeg and FFprobe.', nil);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  LocalMedia, Temp: String;
begin
  Result := '';
  Temp := ExpandConstant('{tmp}');
  try
    if not HasWebView then begin
      ExtractTemporaryFile('Webview2.exe');
      if not Exec(Temp + '\Webview2.exe', '/silent /install', Temp,
        SW_SHOW, ewWaitUntilTerminated, Code) or not HasWebView then begin
        Result := 'Microsoft WebView2 could not be installed. Check your internet connection and retry.';
        exit;
      end;
    end;
    LocalMedia := ExpandConstant('{param:FFMPEGDIR|}');
    if LocalMedia <> '' then begin
      MediaPath := LocalMedia;
    end else begin
      DownloadPage.Clear;
      DownloadPage.Add('{#MediaSource}', 'ffmpeg.7z', '{#MediaHash}');
      DownloadPage.Show;
      try
        DownloadPage.Download;
      finally
        DownloadPage.Hide;
      end;
      ExtractPage.Clear;
      ExtractPage.Add(Temp + '\ffmpeg.7z', Temp + '\media', True);
      ExtractPage.Show;
      try
        ExtractPage.Extract;
      finally
        ExtractPage.Hide;
      end;
      MediaPath := Temp + '\media\ffmpeg-9.0.2-full_build\bin';
    end;
    if (not FileExists(MediaPath + '\ffmpeg.exe')) or
       (not FileExists(MediaPath + '\ffprobe.exe')) then
      Result := 'Recording tools were not found. Please check your connection and run Setup again.';
  except
    Result := GetExceptionMessage;
  end;
end;
