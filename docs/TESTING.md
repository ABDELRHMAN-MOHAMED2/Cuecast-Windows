# Testing Cuecast on Windows

Run `./build.ps1` in a Windows PowerShell session from the repository root. The automated build workflow uses `-SkipMediaCheck` to compile without an interactive desktop. It checks the published files and JavaScript syntax.

## Interactive smoke test

Close any earlier self-test. Use an unlocked Windows desktop with working graphics drivers and the FFmpeg tools installed.

```powershell
$test = Start-Process .\artifacts\App\Cuecast.exe -ArgumentList '--self-test' -Wait -PassThru
if ($test.ExitCode -ne 0) { throw 'Self-test failed. Check Cuecast.log.' }
$run = Get-ChildItem .\artifacts\Build\Checks -Directory |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
Get-Content (Join-Path $run.FullName 'Data\Cuecast.log') -Tail 8
```

Look for a final `PASS`. The harness uses a test window, generated tones and a mock camera. It checks the recording controls, pause and resume, recovery from saved media, export, course creation with Arabic names and camera compositing. Each run gets separate data and output folders.

The optional `--self-test --area-check` also records a **live desktop rectangle**. Use a clean desktop and keep other windows and notifications away from the test pattern. A foreground window can appear in the test video or invalidate the pixel check. Do not upload the test folder.

## Manual release checks

- Check a short display, window and area recording with the prompter visible. Confirm the script and control bar are absent in playback.
- Check the physical camera and microphone, system audio and synchronization after a pause. Export twice with opposite tracks muted.
- Verify a long recording on the intended hardware, including free space, performance and the five-minute segment boundary.
- For Drive changes, use a dedicated account and non-sensitive test media. Verify sign-in, upload, retry and sign-out. Never attach a client JSON file or access token to a report.
