# Contributing

Build from the [README](README.md) and use the [test guide](docs/TESTING.md). Keep pull requests focused. Include the Windows version, FFmpeg version and steps used to test the change. Describe any hardware or Google Drive checks you could not perform.

## Code map

| Location in `src/Cuecast` | Responsibility |
| --- | --- |
| `Program.cs`, `Windows.cs`, `Lifetime.cs` | WebView2 host, native windows, shortcuts and process lifetime |
| `Capture.cs`, `Media.cs` | Capture, audio tracks, recovery and export |
| `Courses.cs`, `Drive.cs` | Local courses and optional Google Drive integration |
| `ui/` | Adapted Cuecast UI and the Windows message bridge |
| `Checks.cs` | Interactive smoke test |

Keep the [original creator's attribution](CREDITS.txt) and [MIT notice](LICENSE) intact. Review dependency and lockfile changes together. Only commit source and intentionally public assets. Check staged files for personal paths, credentials and recordings. Use synthetic media in screenshots and bug reports.
