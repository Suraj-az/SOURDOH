# Builds SOURDOH.exe from .\src with the C# compiler that ships with Windows (.NET Framework 4.8) - no SDK needed.
# Also renders the app icon and the browser extension's icons.
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Out path] [-Debug]
param([string]$Out = (Join-Path $PSScriptRoot 'SOURDOH.exe'), [switch]$Debug)
$ErrorActionPreference = 'Stop'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path "$fw\csc.exe")) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw 'The .NET Framework C# compiler (csc.exe) was not found.' }
$src = Join-Path $PSScriptRoot 'src'
$assets = Join-Path $PSScriptRoot 'assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
New-Item -ItemType Directory -Force -Path (Split-Path $Out -Parent) | Out-Null
$refs = @("$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll",
    'System.dll', 'System.Core.dll', 'Microsoft.VisualBasic.dll')
# Windows notifications with buttons use the Windows Runtime; its metadata ships with Windows 10/11
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$sysRuntime = Get-ChildItem (Join-Path $gac 'System.Runtime') -Recurse -Filter System.Runtime.dll -ErrorAction SilentlyContinue | Select-Object -First 1
$sysRtInterop = Get-ChildItem (Join-Path $gac 'System.Runtime.InteropServices.WindowsRuntime') -Recurse -Filter *.dll -ErrorAction SilentlyContinue | Select-Object -First 1
$winrt = @("$wm\Windows.Data.winmd", "$wm\Windows.UI.winmd", "$wm\Windows.Foundation.winmd", "$fw\System.Runtime.WindowsRuntime.dll")
$useWinrt = $sysRuntime -and $sysRtInterop -and -not ($winrt | Where-Object { -not (Test-Path $_) })
if ($useWinrt) { $refs += $winrt; $refs += $sysRuntime.FullName; $refs += $sysRtInterop.FullName } else { Write-Host 'Windows Runtime metadata not found: building with tray balloons only.' -ForegroundColor Yellow }

function Invoke-Csc([string]$target, [string]$icon) {
    $argv = @('/nologo', '/target:winexe', '/platform:anycpu', '/utf8output', '/codepage:65001', '/nowarn:1591,0649,0169,0414,0067', "/out:$target")
    $argv += if ($Debug) { '/debug+', '/optimize-' } else { '/optimize+', '/debug-' }
    if ($useWinrt) { $argv += '/define:WINRT' }
    if ($icon -and (Test-Path $icon)) { $argv += "/win32icon:$icon" }
    $argv += "/win32manifest:$(Join-Path $src 'app.manifest')"   # Windows 10/11, sharp on every monitor, long paths
    foreach ($r in $refs) { $argv += "/r:$r" }
    foreach ($x in Get-ChildItem "$src\xaml" -Filter *.xaml) { $argv += "/resource:$($x.FullName),$($x.Name)" }
    $argv += "/resource:$(Join-Path $assets 'coffee.png'),coffee.png"
    # the browser extension travels inside the exe (SOURDOH writes it out when it's needed)
    $extRoot = Join-Path $PSScriptRoot 'extension'
    if (Test-Path $extRoot) {
        foreach ($x in Get-ChildItem $extRoot -Recurse -File) { $argv += "/resource:$($x.FullName),ext/$($x.FullName.Substring($extRoot.Length + 1).Replace('\', '/'))" }
    }
    $argv += (Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName })
    $cscOut = @((& $csc @argv 2>&1 | Out-String) -split "`r?`n")
    $errs = @($cscOut | Where-Object { $_ -match ': error ' })
    $cscOut | Where-Object { $_ -match ': (error|warning) ' } | ForEach-Object { $_ -replace [regex]::Escape($src + '\'), '' } | Select-Object -First 80 | ForEach-Object { Write-Output $_ }
    if ($LASTEXITCODE -ne 0 -or $errs.Count) { Remove-Item $target -ErrorAction SilentlyContinue; Write-Host "BUILD FAILED ($($errs.Count) errors)" -ForegroundColor Red; exit 1 }
}

$ico = Join-Path $assets 'SOURDOH.ico'
if (-not (Test-Path $ico)) {
    # first build without an icon, then let the app render its own icon
    $boot = Join-Path $env:TEMP "sourdoh-boot-$PID.exe"
    Invoke-Csc $boot $null
    & $boot --make-icon $assets | Out-Null
    Remove-Item $boot -ErrorAction SilentlyContinue
}
$ext = Join-Path $PSScriptRoot 'extension\icons'
if ((Test-Path (Join-Path $PSScriptRoot 'extension')) -and (Test-Path (Join-Path $assets 'icon16.png'))) {
    New-Item -ItemType Directory -Force -Path $ext | Out-Null
    foreach ($s in 16, 32, 48, 128) { Copy-Item (Join-Path $assets "icon$s.png") (Join-Path $ext "icon$s.png") -Force }
}
$tmp = "$Out.building"
Invoke-Csc $tmp $ico
if (Test-Path $Out) {
    try { Remove-Item $Out -Force -ErrorAction Stop }
    catch { $old = "$Out.old-$(Get-Date -Format yyyyMMddHHmmss)"; Rename-Item $Out $old; Write-Host "SOURDOH.exe was in use; the old copy was renamed to $(Split-Path $old -Leaf)" -ForegroundColor Yellow }
}
Move-Item $tmp $Out -Force
Write-Host "Built $Out ($([math]::Round((Get-Item $Out).Length / 1KB)) KB)" -ForegroundColor Green
