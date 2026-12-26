<#
  Draws the pictures of the README (docs\images\*.webp) from a real SOURDOH.exe and the pages in this folder.

    powershell -ExecutionPolicy Bypass -File tools\readme-pictures\make.ps1 [-Exe SOURDOH.exe] [-Hid hid.py] [-Only header,queue] [-Reuse]

  1. SOURDOH draws its own pages (--screenshot, scenes in src\Tests.Readme.cs) and Edge draws the extension's panel
  2. Edge puts them into pictures.html, one element for each picture
  3. FFmpeg writes them as WebP

  -Exe     the program to show; it runs with a data folder of its own
  -Tools   folders with ffmpeg.exe and yt-dlp.exe (default third_party, see tools\fetch-deps.ps1)
  -Hid     a script that starts a program on a desktop of its own, so no window appears: python hid.py -t <seconds> <program> ...
  -Only    just these pictures
  -Reuse   keeps the screenshots of the last run and only draws the pictures again
  Needs Windows, Edge and Python. Keep this file ASCII-only (Windows PowerShell 5.1).
#>
param([string]$Exe = '', [string[]]$Tools = @(), [string]$Hid = '', [string[]]$Only = @(), [switch]$Reuse,
      [string]$Edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe")
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $root 'out\readme-pictures'; $shots = Join-Path $out 'shots'; $images = Join-Path $root 'docs\images'
if (-not $Exe) { $Exe = Join-Path $root 'SOURDOH.exe' }
if (-not $Tools) { $Tools = @(Join-Path $root 'third_party') }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
function Find-Tool([string]$name) {
    $f = @(Get-ChildItem -LiteralPath $Tools -Recurse -Filter $name -ErrorAction SilentlyContinue)[0]
    if ($f) { return $f.FullName }
    $c = Get-Command $name -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    throw "$name wasn't found in $($Tools -join ', '). Run tools\fetch-deps.ps1, or give the folders with -Tools."
}
$ffmpeg = Find-Tool 'ffmpeg.exe'; $ytdlp = Find-Tool 'yt-dlp.exe'
$python = (Get-Command python).Source
New-Item -ItemType Directory -Force $shots | Out-Null
$enc = New-Object Text.UTF8Encoding $false

# starts a program, on a desktop of its own when -Hid is given
function Start-Quiet([string]$file, [string[]]$al, [int]$seconds = 90) {
    if ($Hid) { $al = @("`"$Hid`"", '-t', "$seconds", "`"$file`"") + $al; $file = $python }
    $p = Start-Process $file -ArgumentList $al -PassThru -WindowStyle Hidden; $null = $p.Handle; $p
}
function Wait-All($list, [int]$seconds = 100) {
    $end = (Get-Date).AddSeconds($seconds)
    foreach ($x in $list) {
        if (-not $x.P.WaitForExit([Math]::Max(1, [int]($end - (Get-Date)).TotalMilliseconds))) { $x.P.Kill(); throw "$($x.N) took too long" }
        if ($x.P.ExitCode) { throw "$($x.N) ended with code $($x.P.ExitCode)" }
    }
}

if (-not $Reuse) {
    Get-ChildItem $shots -File -Recurse | Remove-Item
    # lane, width, height, settings, pages, states
    $lanes = @(
        @('main', 1060, 800, '', '', 'readme-download,readme-queue,readme-convert'),
        @('list', 1060, 700, '', '', 'readme-playlist'),
        @('size', 1060, 760, 'UI.Scale=1.3', '', 'readme-size'),
        @('look1', 1060, 700, 'UI.DarkTheme=plum;UI.Accent=pink', '', 'readme-queue'),
        @('look2', 1060, 700, 'UI.Mode=light;UI.LightTheme=paper;UI.Accent=orange', '', 'readme-queue'),
        @('look3', 1060, 700, 'UI.DarkTheme=ocean;UI.Accent=teal', '', 'readme-queue')
    )
    # each lane has its own data folder, so they run side by side
    $run = foreach ($l in $lanes) {
        $data = Join-Path $out "data-$($l[0])"; Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
        $env:SOURDOH_DATA = $data; $env:SOURDOH_SHOT_DEMO = '1'; $env:SOURDOH_SHOT_W = $l[1]; $env:SOURDOH_SHOT_H = $l[2]
        if ($l[3] -match 'UI.Scale=([\d.]+)') { $env:SOURDOH_SHOT_W = [int]($l[1] * $Matches[1]); $env:SOURDOH_SHOT_H = [int]($l[2] * $Matches[1]) }
        $env:SOURDOH_SHOT_SET = "Download.Folder=D:\Videos;Tools.Ffmpeg=$ffmpeg;Tools.YtDlp=$ytdlp;$($l[3])"; $env:SOURDOH_SHOT_PAGES = $l[4]; $env:SOURDOH_SHOT_STATE = $l[5]
        if (-not $l[4]) { $env:SOURDOH_SHOT_PAGES = ' ' }
        @{ N = "screenshots ($($l[0]))"; P = (Start-Quiet $Exe @('--screenshot', "`"$shots\$($l[0])`"")) }
    }
    Remove-Item Env:SOURDOH_DATA, Env:SOURDOH_SHOT_* -ErrorAction SilentlyContinue
    $run = @($run) + @{ N = "the extension's panel"; P = (Start-Quiet $python @("`"$root\tools\test-extension.py`"", '--only', 'readme', '--lane', '8', '--shots', "`"$shots\panel`"")) }
    Wait-All $run
    $bad = @(Get-ChildItem $shots -Recurse -Filter error.txt); if ($bad) { throw (Get-Content $bad[0].FullName -Raw) }
}

$need = @([regex]::Matches([IO.File]::ReadAllText("$PSScriptRoot\pictures.html"), 'data-shot="([^"]+)"') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique | Where-Object { -not (Test-Path "$shots\$_") })
if ($need) { throw "Missing screenshots: $($need -join ', '). Is $Exe built from this source?" }

# every picture is a <figure id="..." data-size="width,height"> in pictures.html; #name shows only that one
$html = [IO.File]::ReadAllText("$PSScriptRoot\pictures.html")
$page = 'file:///' + "$PSScriptRoot\pictures.html".Replace('\', '/').Replace(' ', '%20') + '?shots=' + [Uri]::EscapeDataString('file:///' + $shots.Replace('\', '/') + '/')
Get-ChildItem $out -Filter *.png | Remove-Item
$todo = @([regex]::Matches($html, '<figure id="([a-z-]+)" data-size="(\d+),(\d+)"') | ForEach-Object { ,@($_.Groups[1].Value, $_.Groups[2].Value, $_.Groups[3].Value) } | Where-Object { -not $Only -or $Only -contains $_[0] })
for ($i = 0; $i -lt $todo.Count; $i += 5) {
    $some = $todo[$i..([Math]::Min($i + 5, $todo.Count) - 1)]
    foreach ($t in $some) {
        $null = Start-Quiet $Edge @('--headless=new', "`"--user-data-dir=$out\edge-$($t[0])`"", '--no-first-run', '--disable-sync', '--disable-features=msImplicitSignin', '--allow-file-access-from-files', '--hide-scrollbars',
            '--force-device-scale-factor=1.5', '--default-background-color=00000000', "--window-size=$($t[1]),$($t[2])", '--virtual-time-budget=4000', "`"--screenshot=$out\$($t[0]).png`"", "`"$page#$($t[0])`"") 40
    }
    $end = (Get-Date).AddSeconds(40)
    while (@($some | Where-Object { -not (Test-Path "$out\$($_[0]).png") }).Count) { if ((Get-Date) -gt $end) { throw 'Edge took too long' }; Start-Sleep -Milliseconds 200 }
    Start-Sleep -Milliseconds 400
}
foreach ($png in Get-ChildItem $out -Filter *.png) {
    $to = Join-Path $images "$($png.BaseName).webp"
    foreach ($q in 94, 90, 86, 82, 76, 70) {
        & $ffmpeg -v error -y -i $png.FullName -c:v libwebp -pix_fmt yuva420p -quality $q -compression_level 6 -preset picture $to
        if ($LASTEXITCODE) { throw "FFmpeg couldn't write $to" }
        if ((Get-Item $to).Length -lt 250KB) { break }
    }
    Write-Host ('{0,-16} {1,4} KB  quality {2}' -f $png.BaseName, [int]((Get-Item $to).Length / 1KB), $q)
}
