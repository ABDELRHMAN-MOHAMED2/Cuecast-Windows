# Building the Windows installer

Use a clean Windows x64 checkout with PowerShell 7, the .NET 10 SDK and Inno Setup 7.1.1. From the repository root run

```powershell
.\installer\Build-Setup.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

The script publishes a self-contained Windows x64 application, copies the runtime notices and checks the Microsoft signature on the downloaded WebView2 bootstrapper. The output is `artifacts/release/Setup.exe` with its SHA-256 checksum in `SHA256SUMS.txt`. The [installer workflow](../.github/workflows/installer.yml) tests the online installation on a clean runner.

Setup installs for the current user. The default location is `%LOCALAPPDATA%\Programs\Cuecast Windows`. It checks for WebView2 and runs Microsoft's bootstrapper if necessary. It downloads [Gyan's FFmpeg 9.0.2 full build](https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2), verifies the archive and executable hashes, and installs FFmpeg and FFprobe next to Cuecast. These tools are separate downloads and are not embedded in Setup.exe. The installer does not modify the system PATH.

For testing with the exact same media binaries already available, pass `/FFMPEGDIR="D:\path\to\bin"` to Setup. Both executable hashes must match. Close Cuecast before updating or removing it. The uninstaller removes installed files and leaves personal data and recordings in place.

Keep the version in the installer definition, publish script and release tag in sync. Before publishing a release, run the [interactive checks](../docs/TESTING.md) from the installed App folder and compare the uploaded asset digest with the local checksum.
