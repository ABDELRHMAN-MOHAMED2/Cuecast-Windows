<p align="center"><img src="src/Cuecast/ui/assets/icon.png" width="80" alt="Cuecast icon"></p>

# Cuecast for Windows

Record a lesson while reading a script that stays out of the video. Cuecast for Windows is an independent, open-source port for Windows x64.

**Original creator and founder** — [Mohammed Fathy (@SecFathy)](https://github.com/SecFathy) created [Cuecast for macOS](https://github.com/SecFathy/Cuecast). This community port adapts his interface and replaces the macOS recording engine with a Windows implementation.

[الدليل بالعربي](docs/README.ar.md) · [Build and run](#build-and-run) · [Testing](docs/TESTING.md) · [Credits](CREDITS.txt) · [MIT license](LICENSE)

![Cuecast teleprompter editor on Windows with an Arabic sample script](docs/teleprompter.png)

## Install on Windows 11 x64

**[Download Setup.exe](https://github.com/ABDELRHMAN-MOHAMED2/Cuecast-Windows/releases/latest/download/Setup.exe)** · [Release notes and SHA-256](https://github.com/ABDELRHMAN-MOHAMED2/Cuecast-Windows/releases/latest)

Run Setup, choose a writable folder and launch **Cuecast for Windows** from Start. No SDK or separate .NET installation is required. Keep the PC online during setup. It downloads approximately 161 MiB of verified FFmpeg tools and installs Microsoft WebView2 if missing. Setup is unsigned and Windows may show an unknown publisher warning. Compare `Get-FileHash .\Setup.exe` with `SHA256SUMS.txt` from the release.

Your recordings, courses and local data are stored in `Recordings`, `Courses` and `Data` under the selected folder. Uninstall through **Settings → Apps → Installed apps**. Personal files stay in place.

## What you can do

- Capture a display, one window or a selected area. Add a camera bubble, a countdown and a floating recording bar.
- Paste an Arabic, English or mixed-language script. Adjust the reading speed, font size, spacing, opacity and alignment.
- Record the microphone and system sound separately. Change their levels when exporting an MP4 or MOV with H.264 or HEVC.
- Pause and resume a take. On startup, Cuecast attempts to recover unfinished recordings from saved segments.
- Group lessons into courses. Keep them local or connect a Google Drive folder for optional uploads.

## Build and run

Use a **Windows 11 x64** PC with a writable checkout. This project targets .NET 10 and uses Windows Graphics Capture.

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
2. Install a [full Windows build of FFmpeg](https://www.gyan.dev/ffmpeg/builds/) with `gfxcapture`, `libx264` and `libx265`. Put `ffmpeg.exe` and `ffprobe.exe` on your PATH or in `artifacts\App\`. The development build used FFmpeg 9.0.2.
3. Open PowerShell in the repository root and run

```powershell
.\build.ps1
.\artifacts\App\Cuecast.exe
```

The script checks the media tools, restores the locked NuGet packages and publishes the app. Keep the whole `App` folder together. The executable is framework-dependent and unsigned.

## First recording

Choose **Record** and select a source. The microphone and camera start off. System audio starts on and includes sounds from other apps. Open **Teleprompter**, paste the script, show the floating reader and start a short test. Review the saved file in **Library** before recording a full lesson.

| Default shortcut | Action |
| --- | --- |
| `Ctrl + Shift + 9` | Start, stop or cancel the countdown |
| `Ctrl + Shift + 8` | Pause or resume recording |
| `Ctrl + Shift + 0` | Play or pause the reader during recording |
| `Space` / `↑` / `↓` / `Home` | Control playback, speed and position in the reader |

## Storage and privacy

With the default build layout, projects are in `artifacts/Recordings`, exported lessons in `artifacts/Courses` and settings, scripts and browser data in `artifacts/Data`. **Back up that folder before cleaning build outputs.** You can change the recording location in Settings. Keep each `.cuecast` directory intact to retain the separate tracks.

Google Drive is optional. In **Courses**, follow the setup steps to import your own Google OAuth desktop client, sign in and choose or create a folder. A linked course uploads new lessons after export. The app uses the `drive.file` scope and protects saved credentials with Windows user-specific encryption. Keep OAuth files, logs, scripts, recordings and browser profiles out of pull requests.

## Current limits

Click highlights work in display and area capture. In window capture, position the camera before starting each take. The Windows and macOS project formats may differ. Script exclusion applies to Cuecast's own capture path. Check other screen-sharing apps separately.

The [test guide](docs/TESTING.md) distinguishes synthetic tests from checks that require physical devices or a Google account. Contributions are welcome via [pull requests](CONTRIBUTING.md).

## Attribution

The adapted UI and icon come from [SecFathy/Cuecast at 0183658](https://github.com/SecFathy/Cuecast/tree/0183658707825e4effafb3a645272bace8a28fed). The original MIT notice is preserved in [LICENSE](LICENSE). The Windows host uses WinForms, WebView2, NAudio and external FFmpeg tools. See [credits and dependency notices](CREDITS.txt).
