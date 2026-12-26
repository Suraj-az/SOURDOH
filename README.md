<p align="center"><img src="docs/images/icon.png" width="96" alt=""></p>
<h1 align="center">SOURDOH</h1>
<p align="center"><i>by Suraj.az</i></p>
<p align="center">A small Windows app that downloads video and audio from about 1,750 sites, converts media files, and works with your browser.</p>

![The queue](docs/images/queue.png)

It uses [yt-dlp](https://github.com/yt-dlp/yt-dlp) for downloading and [FFmpeg](https://ffmpeg.org) for everything to do with media. SOURDOH itself is one file: the program, its installer and the browser extension. It needs Windows 10 or 11 and no admin rights. When you close the window it waits in the tray and uses no CPU there.

## Install

1. Download **SOURDOHSetup** from the [latest release](https://github.com/Suraj-az/SOURDOH/releases/latest) and open it.
2. Choose how to run it.
   - **Install** adds it to the Start menu and to Windows' list of apps.
   - **Standalone** runs it from its folder and keeps everything in a `data` folder beside it. Nothing is added to Windows.
3. SOURDOH offers to download yt-dlp when you start it. **Settings › Updates & tools** installs FFmpeg and a JavaScript runtime (YouTube needs one).
4. Paste a link and press **Fetch**, or press **Download** right away.

SOURDOH isn't signed with a paid certificate, so Windows may show "Windows protected your PC". Choose **More info › Run anyway**.

**Updates:** SOURDOH looks for a new version once a day and tells you. **Settings › About** updates it with one click. There you can also let it update by itself, or turn this off. An update keeps your settings, queue and history.

**Uninstall:** Settings › About, or Windows' list of apps. Files you downloaded are never touched.

## What it does

**Download**
- Video, audio only, video without sound, thumbnails or subtitles, with the quality, format and codec you choose.
- See what you will get, how big it is and what the file will be called before you download.
- Presets for the choices you use often. One is the default for the extension and the shortcuts.
- Playlists and channels: filter, pick the videos you want, and skip the ones you already have.
- One file per chapter, a time range, even loudness, sponsor segments marked or cut (SponsorBlock).
- A folder for each site or playlist.

![The Download page](docs/images/download.png)

**Queue**
- Several downloads at the same time, with the newest at the top.
- Pause and go on later, also after a restart.
- Quiet hours: full speed between two times, wait or go slowly the rest of the day.
- Downloads wait when the drive runs low.

**Convert**
- H.264, HEVC, AV1, VP9, ProRes, DNxHR, GIF, MP3, AAC, Opus, FLAC, WAV, JPEG, PNG, WebP, AVIF, BMP and TIFF. Uses the graphics card when it can.
- Tells you before you start how long it takes, how big the file gets and whether it is worth it.
- Fits a file into a size, such as 10 MB.
- Setups for the choices you use often.
- Can be added to the right-click menu of media files.

![The Convert page](docs/images/convert.png)

**Everywhere**
- `Ctrl + Alt + D` downloads the link you copied, in any program. Every shortcut can be changed.
- Limits for CPU, cores and speed, so it stays out of the way.
- Dark and light themes, accent colors and interface size.
- The **Guide** (`F1`) explains the rest. Search in Settings covers it too.

## Browser extension

<img src="docs/images/extension.png" width="300" align="right" alt="The extension's panel">

For Chrome, Edge, Brave, Vivaldi and Opera. It wears the theme and accent color you chose in SOURDOH.

1. Open `chrome://extensions` (Edge: `edge://extensions`) and turn on **Developer mode**.
2. Choose **Load unpacked** and pick the folder shown in **Settings › Browser extension**.
3. Pin SOURDOH and click it on a video page. SOURDOH asks once whether the extension may connect.

After an update of SOURDOH, press the reload arrow on the extensions page.

The extension talks only to SOURDOH on your own PC, and puts nothing into the pages you visit. For videos that need a login it can send your login for that one site. SOURDOH keeps it in memory, by default uses it only when the site asks, and hands it to yt-dlp in a temporary file that is deleted right after. You can turn this off in Settings › Network.

<br clear="right">

## Sites

These worked with public videos and no login on 18 November 2026: YouTube, Instagram posts, Facebook, X, Twitch, SoundCloud, Dailymotion, Bilibili, Pinterest, LinkedIn, Bandcamp, Mixcloud and Streamable.

Vimeo, Reddit, Instagram reels and stories, and everything private or age-restricted need your login. TikTok could not be checked: it is blocked on the network the test ran on. If a site is blocked on yours, a proxy (Settings › Network) or a VPN helps.

Sites change often. When a download fails, update yt-dlp first.

Download only what you have the right to, and respect the rules of the site it comes from.

## Privacy

SOURDOH collects nothing and has no accounts. It connects to the sites you download from, to GitHub for updates of itself and of yt-dlp, and to SponsorBlock if you turn that on. Looking for an update reads one small text file and sends nothing about you or your PC.

Settings, queue, history and logs are in `%APPDATA%\SOURDOH`, or in the `data` folder of a standalone copy. **Settings › About** opens them.

## Command line

```
SOURDOH.exe <link>             open a link
SOURDOH.exe --quick <link>     download it with the default preset
SOURDOH.exe <file> ...         open files in the converter
SOURDOH.exe --tray             start in the tray

SOURDOH.exe --install   [--desktop] [--startup] [--explorer] [--no-launch] [--quiet]
SOURDOH.exe --uninstall [--quiet] [--remove-data]
SOURDOH.exe --portable         run standalone from this folder
```

A SOURDOH that is already running receives links and files. Other programs can also open `sourdoh://download?url=<link>&preset=mp3`.

## Build

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

This uses the C# compiler that comes with Windows (C# 5, .NET Framework 4.8). No SDK is needed. [CONTRIBUTING.md](CONTRIBUTING.md) explains the source, the tests and how a release is made. What changed in each version is in [CHANGELOG.md](CHANGELOG.md).

## Support

SOURDOH is free and open source. If it saves you time, you can buy me a coffee. Thank you!

<a href="https://buymeacoffee.com/suraj.az"><img src="assets/coffee.png" height="48" alt="Buy me a coffee"></a>

Found a problem or have an idea? [Open an issue](https://github.com/Suraj-az/SOURDOH/issues).

## License

[GPL-3.0](LICENSE). yt-dlp, FFmpeg and the other programs SOURDOH works with keep their own licenses: [THIRD-PARTY.md](THIRD-PARTY.md).
