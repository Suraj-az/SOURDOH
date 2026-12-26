<#
  Makes SOURDOHSetup-<version>.exe: SOURDOH.exe with yt-dlp, FFmpeg, FFprobe, Deno and their licenses packed behind it.

    powershell -ExecutionPolicy Bypass -File tools\build-setup.ps1 [-Exe SOURDOH.exe] [-Out dist\SOURDOHSetup-1.0.0.exe]

  Without -Exe it builds the program first. Run tools\fetch-deps.ps1 once before.
  Packed blocks are kept in third_party\_cache, so only the first run takes a few minutes. Windows PowerShell 5.1; keep this file ASCII-only.
#>
param([string]$Exe = '', [string]$Out = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent; $tp = "$root\third_party"
$full = { param($p) $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($p) }
if (-not $Exe) { $Exe = "$root\SOURDOH.exe"; & "$root\build.ps1" -Out $Exe }
$Exe = & $full $Exe
$v = (Get-Item -LiteralPath $Exe).VersionInfo
if (-not $Out) { $Out = "$root\dist\SOURDOHSetup-$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart).exe" }
$Out = & $full $Out
foreach ($f in 'yt-dlp.exe', 'ffmpeg.exe', 'ffprobe.exe', 'deno.exe') { if (-not (Test-Path "$tp\bin\$f")) { throw "$f is missing. Run tools\fetch-deps.ps1 first." } }
$stage = Join-Path ([IO.Path]::GetTempPath()) "sourdoh-stage-$PID"
try {
    New-Item -ItemType Directory -Force "$stage\bin", "$stage\licenses", (Split-Path $Out) | Out-Null
    Copy-Item "$tp\bin\yt-dlp.exe", "$tp\bin\ffmpeg.exe", "$tp\bin\ffprobe.exe", "$tp\bin\deno.exe" "$stage\bin"
    Copy-Item "$tp\licenses\*" "$stage\licenses"
    Copy-Item "$root\THIRD-PARTY.md" "$stage\licenses\THIRD-PARTY.txt"; Copy-Item "$root\LICENSE" "$stage\licenses\SOURDOH-GPL-3.0.txt"
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot\PayloadPacker.cs"))
    Write-Host ([SourdohPayload]::Pack($Exe, $stage, "$Out.building", "$tp\_cache"))
    Move-Item "$Out.building" $Out -Force
} finally { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host ("Made {0} ({1:n1} MB)" -f $Out, ((Get-Item $Out).Length / 1MB)) -ForegroundColor Green
