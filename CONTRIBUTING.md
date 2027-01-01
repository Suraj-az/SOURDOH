# Working on SOURDOH

## Source

- `src/*.cs`: the program, C# 5 and WPF on .NET Framework 4.8. `build.ps1` compiles it with the compiler that comes with Windows, so newer C# (`$""`, `?.`, `nameof`, `out var`) doesn't work.
- `src/xaml`: the windows and the style sheet. They travel inside the exe and are read at start.
- `extension`: the browser extension (Manifest V3, plain JavaScript). It travels inside the exe too.
- `third_party`: the programs that come with SOURDOH. `tools\fetch-deps.ps1` downloads the pinned versions; only their licenses are in git.
- `tools`: tests, and the tools that make and sign the setup.

| File | What it is about |
|---|---|
| `Program.cs`, `Setup.cs`, `Payload.cs` | start, tray, notifications; installing and uninstalling; the programs packed into the setup |
| `Downloads.cs`, `Media.cs`, `Tools.cs`, `Login.cs` | the queue, reading links, yt-dlp and FFmpeg, browser logins |
| `Convert.cs` | the converter |
| `Bridge.cs` | the connection to the extension (127.0.0.1 only) |
| `Updates.cs`, `UpdateKey.cs` | updates of SOURDOH itself |
| `Ui.*.cs`, `Themes.cs`, `Anim.cs` | the pages, colors and motion |
| `Tests*.cs` | the self-test |

## Tests

Always give tests a data folder of their own. With one, they never touch your settings, your Downloads folder or Windows' settings.

```
set SOURDOH_DATA=%TEMP%\sourdoh-test
SOURDOH.exe --selftest report.txt
SOURDOH.exe --screenshot <folder>
```

- `SOURDOH_TEST_ONLY=ui,convert` runs only those sections, `SOURDOH_TEST_OFFLINE=1` leaves out the downloads, and `SOURDOH_TEST_YOUTUBE=1` uses YouTube instead of other sites.
- `SOURDOH_SHOT_PAGES=download,settings:tools,settings:guide:end,settings:search=proxy` picks the pages. `SOURDOH_SHOT_W`, `SOURDOH_SHOT_H` and `SOURDOH_SHOT_SET=UI.Mode=light;UI.Scale=1.25` set the window size and the settings.
- `tools\test-setup.ps1 -Part install` tests installing, updating and uninstalling inside a sandbox folder. The file lists its parts.
- `tools\test-extension.py` tests the extension in Edge. It needs Python.

## Making a release

1. Set the version in `src\Program.cs` (both attributes) and `extension\manifest.json`, and write the changelog.
2. Run `tools\fetch-deps.ps1`, then `tools\build-setup.ps1`. This makes `dist\SOURDOHSetup-<version>.exe`: SOURDOH.exe with yt-dlp, FFmpeg and Deno packed behind it.
3. Sign it: `tools\sign-update.ps1 -Setup dist\SOURDOHSetup-1.0.2.exe -Key <key file>`. This writes `sourdoh-update.txt`.
4. Make a release with the tag `v<version>` and upload both files. Installed copies find it within a day.

`tools\new-update-key.ps1` makes the signing key, once. Keep the key file and its passphrase outside this folder, with a backup. Without them nobody can publish an update that installed copies accept.
