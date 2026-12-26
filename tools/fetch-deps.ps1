<#
  Gets the programs that come with SOURDOH into third_party\bin:

    yt-dlp.exe               yt-dlp 2026.12.12, the official Windows program
    ffmpeg.exe, ffprobe.exe  FFmpeg, built by github.com/Suraj-az/Pluto-media (sources and build recipe are in the same release)
    deno.exe                 Deno 2.9.10, the official Windows program

    powershell -ExecutionPolicy Bypass -File tools\fetch-deps.ps1 [-Force]

  Every download is pinned by its SHA-256; another file is refused and deleted. Downloads stay in third_party\_dl (not in git).
  For a new version change the address and the SHA-256 here, the version in THIRD-PARTY.md and the license in third_party\licenses.
  Windows PowerShell 5.1; keep this file ASCII-only.
#>
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$tp = Join-Path (Split-Path $PSScriptRoot -Parent) 'third_party'
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
$deps = @(
    @{ Url = 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe'
       Sha256 = '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'; Files = @('yt-dlp.exe') },
    @{ Url = 'https://github.com/Suraj-az/Pluto-media/releases/download/media-041c50a8e224/pluto-x64.zip'
       Sha256 = '14379319712d9915cefa111eb98ebe26862d4e964b8d362831be0293225159cc'; Files = @('ffmpeg.exe', 'ffprobe.exe') },
    @{ Url = 'https://github.com/denoland/deno/releases/download/v2.9.10/deno-x86_64-pc-windows-msvc.zip'
       Sha256 = 'a450f28de01bcad49005eb4a1963883e871c19a0a1f642292882e5d079f3482d'; Files = @('deno.exe') }
)
New-Item -ItemType Directory -Force "$tp\bin", "$tp\_dl" | Out-Null
foreach ($d in $deps) {
    $name = ($d.Url -split '/')[-1]
    $dl = "$tp\_dl\$($d.Sha256.Substring(0, 12))-$name"
    $mark = "$tp\_dl\$($d.Sha256.Substring(0, 12)).ok"      # written last; lists the hashes of what was taken out
    $have = -not $Force -and (Test-Path $mark)
    if ($have) { foreach ($l in Get-Content $mark) { $h, $f = $l -split ' ', 2; if (-not (Test-Path "$tp\bin\$f") -or (Get-FileHash "$tp\bin\$f").Hash -ne $h) { $have = $false } } }
    if ($have) { Write-Host "$($d.Files -join ', '): already here"; continue }
    if ($Force -or -not (Test-Path $dl) -or (Get-FileHash $dl).Hash -ne $d.Sha256) {
        Write-Host "$($d.Files -join ', '): downloading $($d.Url)"
        Invoke-WebRequest -Uri $d.Url -OutFile $dl -UseBasicParsing
    }
    if ((Get-FileHash $dl).Hash -ne $d.Sha256) { Remove-Item -LiteralPath $dl; throw "${name}: the download isn't the pinned file (another SHA-256); it was deleted" }
    if ($name -like '*.zip') { & $tar -xf $dl -C "$tp\bin" @($d.Files); if ($LASTEXITCODE) { throw "${name}: unpacking failed ($LASTEXITCODE)" } } else { Copy-Item $dl "$tp\bin\$name" -Force }
    [IO.File]::WriteAllLines($mark, [string[]]($d.Files | ForEach-Object { "$((Get-FileHash "$tp\bin\$_").Hash) $_" }))
    Write-Host "$($d.Files -join ', '): ok"
}
