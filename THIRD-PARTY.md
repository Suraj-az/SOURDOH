# Third-party software and names

SOURDOHSetup brings the programs below and puts them into the `bin` folder of SOURDOH. They are separate programs that SOURDOH starts, and they keep their own licenses. The full texts are installed in the `licenses` folder; here they are in [third_party/licenses](third_party/licenses). You may replace each program with another build.

| Program | Version | License | Source code |
|---|---|---|---|
| yt-dlp.exe | 2026.12.12 | [Unlicense](third_party/licenses/yt-dlp-Unlicense.txt). The Windows program also contains [parts under other licenses](third_party/licenses/yt-dlp-third-party.txt), among them the GPL | [github.com/yt-dlp/yt-dlp](https://github.com/yt-dlp/yt-dlp/tree/2026.12.12) |
| ffmpeg.exe, ffprobe.exe | FFmpeg 724a7145 | [GPL version 3](third_party/licenses/FFmpeg-GPL-3.0.txt), with the notices of [the libraries inside](third_party/licenses/FFmpeg-notices.txt) | [Pluto-media 041c50a8e224](https://github.com/Suraj-az/Pluto-media/releases/tag/media-041c50a8e224): `Pluto-Dependency-Sources.zip` holds the exact sources, build scripts and patches |
| deno.exe | 2.9.10 | [MIT](third_party/licenses/Deno-MIT.txt) | [github.com/denoland/deno](https://github.com/denoland/deno/tree/v2.9.10) |

`tools/fetch-deps.ps1` lists where each file comes from and its SHA-256. yt-dlp updates itself after the installation, so your copy may be newer than this one.

[SponsorBlock](https://sponsor.ajay.app) data is used through yt-dlp when you turn it on.

The Buy Me a Coffee button identifies [Buy Me a Coffee](https://buymeacoffee.com/). Its branding belongs to its respective owner. Names of sites and products belong to their owners; SOURDOH is not connected with them.

The pictures in the README show films by the [Blender Foundation](https://studio.blender.org/films/) (CC BY).
