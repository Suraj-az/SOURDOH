# Tests installing, updating, handing over, signing out, uninstalling and the upgrade from SARDO, all inside a sandbox folder and
# sandbox registry keys. Windows appear, so run it on a hidden desktop:
#   python hid.py -t 60 powershell -ExecutionPolicy Bypass -File tools\test-setup.ps1 -Part install
# Parts: install, bundle, damaged, handover, update, selfupdate (needs Python), hung, signout, uninstall, sardo. Each takes about a minute. The report goes to -Out.
# -Exe is the setup file (tools\build-setup.ps1 makes it).
param([string]$Part = 'install', [string]$Exe = (Get-ChildItem (Join-Path $PSScriptRoot '..\dist') -Filter 'SOURDOHSetup-*.exe' | Sort-Object LastWriteTime | Select-Object -Last 1).FullName, [string]$Work = (Join-Path $PSScriptRoot "..\out\setup-$Part"), [string]$Out = '')
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Work | Out-Null; $Work = (Resolve-Path $Work).Path
if (-not $Out) { $Out = "$Work.txt" }
$box = Join-Path $Work ("box-$Part-" + (Get-Date -Format HHmmss))
$env:SOURDOH_SETUP_SANDBOX = $box; Remove-Item Env:SOURDOH_DATA, Env:SOURDOH_SETUP_AUTO -ErrorAction SilentlyContinue
$inst = "$box\Programs\SOURDOH"; $app = "$inst\SOURDOH.exe"; $data = "$box\AppData\SOURDOH"; $leaf = Split-Path $box -Leaf; $reg = "HKCU:\Software\SOURDOH-Sandbox\$leaf"; $old = "HKCU:\Software\SARDO-Sandbox\$leaf"
$script:lines = @(); $script:bad = 0
function Check($name, $ok, $more = '') { $l = $(if ($ok) { 'PASS  ' } else { $script:bad++; 'FAIL  ' }) + $name + $(if ($more -ne '') { "  -  $more" }); $script:lines += $l; Write-Host $l }
function Till($sec, [scriptblock]$cond) { $e = (Get-Date).AddSeconds($sec); do { if (& $cond) { return $true }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $e); return $false }
function Mine { @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$box\", 'OrdinalIgnoreCase') }) }
function Apps($path = $app) { @(Mine | Where-Object { $_.ExecutablePath -eq $path }) }
function Run($file, $al, $sec = 40) { $h = @{ FilePath = $file; PassThru = $true }; if ($al) { $h.ArgumentList = $al }; $p = Start-Process @h; $null = $p.Handle; if (-not $p.WaitForExit($sec * 1000)) { $p.Kill(); return -99 }; $p.ExitCode }
function Json($f) { try { Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $null } }
function Val($k, $n = '(default)') { try { (Get-ItemProperty $k -ErrorAction Stop).$n } catch { $null } }
# every copy in the box saves inside the box: set before anything can be queued
$saves = "$box\Downloads"
function Inside($file) { New-Item -ItemType Directory -Force $saves, (Split-Path $file) | Out-Null; if (-not (Test-Path $file)) { [IO.File]::WriteAllText($file, (@{ Download = @{ Folder = $saves } } | ConvertTo-Json)) } }
function Strays { @(Get-ChildItem -LiteralPath $real -Force -Filter '.sourdoh-tmp-*' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) }
$real = [Environment]::ExpandEnvironmentVariables([string](Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders').'{374DE290-123F-4565-9164-39C4925E467B}')
if (-not $real) { $real = "$env:USERPROFILE\Downloads" }
$before = Strays; $oldTmp = @(Get-ChildItem $env:TEMP -Filter 'SOURDOH-removed-*.tmp' | ForEach-Object { $_.Name })
function Quiet { Inside "$data\settings.json"; $c = Run $Exe '--install --quiet --desktop --startup --explorer --no-launch'; if ($c -ne 0) { throw "quiet install failed ($c)" } }
function Up($path = $app, $al = '') { $h = @{ FilePath = $path }; if ($al) { $h.ArgumentList = $al }; Start-Process @h; if (-not (Till 20 { (Get-Content "$data\logs\*.log" -ErrorAction SilentlyContinue) -match 'Browser bridge|Port \d+' })) { throw 'SOURDOH did not start' }; Start-Sleep 2 }
# another build: the installed program with something added, packed into a setup again. $other is the program alone.
$other = "$box\other.exe"
function Other($to) {
    Copy-Item $app $other; $f = [IO.File]::Open($other, 'Append'); $f.Write([byte[]](1, 2, 3, 4), 0, 4); $f.Close()
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\build-setup.ps1" -Exe $other -Out $to | Out-Null
}
# a stand-in for yt-dlp that "downloads" for a minute
function FakeTool($to) {
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Add-Type -OutputAssembly $to -OutputType ConsoleApplication -TypeDefinition 'class P { static void Main(string[] a) { if (a.Length > 0 && a[0] == "--version") { System.Console.WriteLine("2026.01.01"); return; } System.Threading.Thread.Sleep(60000); } }'
}
# a yt-dlp of a certain version
function OldTool($to, $v) { Remove-Item $to -ErrorAction SilentlyContinue; Add-Type -OutputAssembly $to -OutputType ConsoleApplication -TypeDefinition "[assembly: System.Reflection.AssemblyFileVersion(`"$v`")] class P$(Get-Random) { static void Main() { } }" }
function Keys { Remove-Item $reg, $old -Recurse -Force -ErrorAction SilentlyContinue }

try {
    Keys
    switch ($Part) {
        'install' {
            $env:SOURDOH_SETUP_AUTO = 'install'
            Check 'the first run installs' ((Run $Exe '') -eq 0)
            Remove-Item Env:SOURDOH_SETUP_AUTO
            Check 'the installed copy starts by itself' (Till 20 { @(Apps).Count -eq 1 })
            Check 'program, extension and shortcuts are there' ((Test-Path $app) -and (Test-Path "$inst\extension\manifest.json") -and (Test-Path "$box\StartMenu\SOURDOH.lnk") -and (Test-Path "$box\Desktop\SOURDOH.lnk"))
            $s = (New-Object -ComObject WScript.Shell).CreateShortcut("$box\StartMenu\SOURDOH.lnk")
            Check 'the shortcut starts it' ($s.TargetPath -eq $app -and $s.WorkingDirectory -eq $inst) $s.TargetPath
            Check 'no half-finished files' (-not (Get-ChildItem $inst | Where-Object { $_.Name -like "SOURDOH.exe.?*" }))
            Check 'Apps entry' ((Val "$reg\Uninstall\SOURDOH" DisplayVersion) -eq (Get-Item $Exe).VersionInfo.FileVersion.Substring(0, 5) -and (Val "$reg\Uninstall\SOURDOH" UninstallString) -like "*$app*--uninstall")
            Check 'starts with Windows, in the tray' ((Val "$reg\Run" SOURDOH) -eq "`"$app`" --tray") (Val "$reg\Run" SOURDOH)
            Check 'sourdoh:// links' (Till 10 { (Val "$reg\Classes\sourdoh\shell\open\command") -eq "`"$app`" `"%1`"" })
            $m = "$reg\Classes\SystemFileAssociations\.mp4\shell\SOURDOH.Convert"
            Check 'right-click entries' ((Val "$m\command") -eq "`"$app`" `"%1`"" -and (Val $m MultiSelectModel) -eq 'Player' -and (Val "$reg\Classes\SystemFileAssociations\.png\shell\SOURDOH.Convert" MUIVerb) -eq 'Convert with SOURDOH')
            Check 'settings say the same' (Till 10 { $g = (Json "$data\settings.json").General; $g.StartWithWindows -and $g.ExplorerMenu })
            Check 'closes when asked' ((Run $app '--exit') -eq 0 -and (Till 15 { @(Apps).Count -eq 0 }))
            Check 'asking again when nothing runs starts nothing' ((Run $app '--exit') -eq 0 -and @(Apps).Count -eq 0)
        }
        'bundle' {
            $c = Run $Exe '--tray'
            Check 'a quiet start without an installation starts nothing' ($c -eq 0 -and -not (Test-Path $inst) -and @(Mine).Count -eq 0) "exit $c"
            $port = "$box\my folder"; New-Item -ItemType Directory $port | Out-Null; Copy-Item $Exe "$port\SOURDOH.exe"; Set-Content "$port\portable.txt" x
            $c = Run "$port\SOURDOH.exe" '--portable --tray'
            Check 'there is no way to run it without installing' ($c -eq 0 -and -not (Test-Path "$port\data") -and @(Mine).Count -eq 0) "exit $c"
            $t = Get-Date; Quiet
            Check 'it installs' ((Test-Path $app) -and (Get-Item $app).Length -lt 5MB) ('{0:0.0} s, program {1:0.0} MB, all {2:0} MB' -f ((Get-Date) - $t).TotalSeconds, ((Get-Item $app).Length / 1MB), ((Get-ChildItem $inst -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))
            $say = @{ 'yt-dlp' = '--version'; 'ffmpeg' = '-version'; 'ffprobe' = '-version'; 'deno' = '--version' }
            foreach ($n in $say.Keys) { $o = @(& "$inst\bin\$n.exe" $say[$n])[0]; Check "$n comes with it and runs" ($LASTEXITCODE -eq 0 -and $o -match '\d') $o }
            $o = & "$inst\bin\deno.exe" eval 'console.log(6*7)'; Check 'Deno runs JavaScript' ($o -eq '42') $o
            Check 'the licenses are there' (@(Get-ChildItem "$inst\licenses" -File).Count -ge 7)
            Check 'nothing half-finished' (-not (Get-ChildItem $inst -Recurse -File | Where-Object { $_.Name -match '\.(new|old)$' }))
            Check 'Apps shows the real size' ([math]::Abs((Val "$reg\Uninstall\SOURDOH" EstimatedSize) * 1KB - (Get-ChildItem $inst -Recurse -File | Measure-Object Length -Sum).Sum) -lt 1MB)
            Remove-Item "$inst\bin\ffmpeg.exe"; $f = [IO.File]::OpenWrite("$inst\bin\deno.exe"); $f.Position = 5000; $f.Write([byte[]](9, 9, 9, 9), 0, 4); $f.Close()
            $env:SOURDOH_SETUP_AUTO = 'install'; $c = Run $Exe ''; Remove-Item Env:SOURDOH_SETUP_AUTO
            & "$inst\bin\ffmpeg.exe" -version | Out-Null; $a = $LASTEXITCODE; $o = & "$inst\bin\deno.exe" eval 'console.log(1)'
            Check 'opening the same setup again repairs missing and damaged programs' ($c -eq 0 -and $a -eq 0 -and $o -eq '1') "exit $c"
            $null = Till 15 { @(Apps).Count -eq 1 }; Start-Sleep 2
            $c = Run $Exe ''; Check 'when nothing is missing it just opens SOURDOH' ($c -eq 0 -and @(Apps).Count -eq 1) "exit $c"
            $null = Run $app '--exit'; $null = Till 15 { @(Apps).Count -eq 0 }
            OldTool "$inst\bin\yt-dlp.exe" '2099.1.2'; $c = Run $Exe '--install --quiet --no-launch'
            Check 'a yt-dlp that updated itself stays' ($c -eq 0 -and (Get-Item "$inst\bin\yt-dlp.exe").VersionInfo.FileVersion -eq '2099.1.2')
            OldTool "$inst\bin\yt-dlp.exe" '2020.1.2'; $c = Run $Exe '--install --quiet --no-launch'
            Check 'an older one is replaced' ($c -eq 0 -and (Get-Item "$inst\bin\yt-dlp.exe").Length -gt 5MB)
            Check 'uninstalling removes everything' ((Run $app '--uninstall --quiet --remove-data') -eq 0 -and -not (Test-Path $inst))
            $null = Till 15 { -not (Get-ChildItem $env:TEMP -Filter 'SOURDOH-removed-*.tmp' | Where-Object { $oldTmp -notcontains $_.Name }) }
        }
        'damaged' {
            $all = [IO.File]::ReadAllBytes($Exe); $cut = "$box\cut\SOURDOHSetup-1.0.0.exe"; New-Item -ItemType Directory "$box\cut" | Out-Null
            $f = [IO.File]::Create($cut); $f.Write($all, 0, 40MB); $f.Close()
            $c = Run $cut '--install --quiet --no-launch'
            Check 'half a download installs nothing' ($c -eq 1 -and -not (Test-Path $app)) "exit $c"
            Quiet; $h = (Get-FileHash $app).Hash; Remove-Item "$inst\bin\*"; Set-Content "$inst\bin\keep.txt" x
            $all[$all.Length - 9000000] = $all[$all.Length - 9000000] -bxor 255; $all[30MB] = $all[30MB] -bxor 255; [IO.File]::WriteAllBytes($cut, $all)
            $c = Run $cut '--install --quiet --no-launch'
            Check 'changed bytes are noticed, the installed program stays' ($c -eq 1 -and (Get-FileHash $app).Hash -eq $h -and @(Get-ChildItem "$inst\bin").Count -eq 1) "exit $c"
            Check 'the log says why' (Select-String "$data\logs\sourdoh-*.log" -Pattern 'setup file is damaged' -Quiet)
            $l = [IO.File]::Open("$inst\bin\deno.exe", 'Create', 'Write', 'None'); $c = Run $Exe '--install --quiet --no-launch' 60; $l.Close()
            Check 'a program that is held open fails cleanly' ($c -eq 1 -and (Get-FileHash $app).Hash -eq $h) "exit $c"
            $c = Run $Exe '--install --quiet --no-launch'
            Check 'and the next try finishes it' ($c -eq 0 -and @(Get-ChildItem "$inst\bin" -Filter *.exe).Count -eq 4 -and -not (Get-ChildItem "$inst\bin" -Filter *.new)) "exit $c"
        }
        'handover' {
            Quiet; Remove-Item "$inst\bin\yt-dlp.exe"; FakeTool "$inst\bin\yt-dlp.exe"; Up $app '--tray'
            $c = Run $app '--quick https://example.com/handed-over'
            Check 'a second start hands its link over and ends' ($c -eq 0 -and (Till 10 { (Get-Content "$data\queue.json" -Raw -ErrorAction SilentlyContinue) -match 'handed-over' })) "exit $c"
            $c = Run $Exe '--tray'
            Check 'the downloaded exe passes on to the installed one' ($c -eq 0 -and @(Apps).Count -eq 1)
            New-Item -ItemType Directory "$box\media files" | Out-Null
            1..12 | ForEach-Object { Set-Content "$box\media files\clip $_.mp4" x }
            $t = Get-Date; $ps = 1..12 | ForEach-Object { $p = Start-Process $app -ArgumentList "`"clip $_.mp4`"" -WorkingDirectory "$box\media files" -PassThru; $null = $p.Handle; $p }
            $done = Till 30 { -not ($ps | Where-Object { -not $_.HasExited }) }
            Check '12 files opened at once reach the one running copy' ($done -and -not ($ps | Where-Object { $_.ExitCode -ne 0 }) -and @(Apps).Count -eq 1) ('{0:0.0} s' -f ((Get-Date) - $t).TotalSeconds)
            Check 'nothing went wrong meanwhile' (-not (Select-String "$data\logs\sourdoh-*.log" -Pattern '\[error\]' -Quiet))
        }
        'update' {
            Quiet
            $s = Json "$data\settings.json"; $s.General | Add-Member FutureKey 7; $s | Add-Member UI ([pscustomobject]@{ DarkTheme = 'oled' }); [IO.File]::WriteAllText("$data\settings.json", ($s | ConvertTo-Json -Depth 9))
            Up $app '--tray'
            $new = "$box\new\SOURDOH.exe"; New-Item -ItemType Directory "$box\new" | Out-Null; Other $new
            $env:SOURDOH_SETUP_AUTO = 'install'; $c = Run $new ''; Remove-Item Env:SOURDOH_SETUP_AUTO
            Check 'a different build updates the running one' ($c -eq 0 -and (Get-FileHash $app).Hash -eq (Get-FileHash $other).Hash) "exit $c"
            Check 'and starts it again' (Till 20 { @(Apps).Count -eq 1 })
            Check 'nothing of the swap is left' (Till 15 { -not (Get-ChildItem $inst | Where-Object { $_.Name -like "SOURDOH.exe.?*" }) })
            Start-Sleep 2; $null = Run $app '--exit'; $null = Till 15 { @(Apps).Count -eq 0 }
            $s = Json "$data\settings.json"
            Check 'settings survive, unknown ones too' ($s.UI.DarkTheme -eq 'oled' -and $s.General.FutureKey -eq 7 -and $s.General.StartWithWindows -and $s.General.ExplorerMenu -and $s.UI.Accent -eq 'blue')
            Check 'menu and start-up entries survive' ((Val "$reg\Classes\SOURDOH.Media" SourdohExe) -eq $app -and (Val "$reg\Run" SOURDOH) -like "*$app*")
            [IO.File]::WriteAllText("$data\settings.json", '{"General":{"Start')
            Check 'updating over damaged settings' ((Run $Exe '--install --quiet --no-launch --startup') -eq 0 -and (Json "$data\settings.json").UI.DarkTheme -eq 'oled' -and (Test-Path "$data\settings.bad.json"))
            $l = [IO.File]::Open("$data\settings.json", 'Open', 'Read', 'None'); $c = Run $Exe '--install --quiet --no-launch --no-startup'; $l.Close()
            Check 'settings that are locked stay as they are' ($c -eq 0 -and (Json "$data\settings.json").UI.DarkTheme -eq 'oled')
            Set-ItemProperty $app IsReadOnly $true
            $l = [IO.File]::Open($app, 'Open', 'Read', 'Read'); $h = (Get-FileHash $app).Hash; $c = Run $new '--install --quiet --no-launch' 30; $l.Close()
            Check 'an exe that is held open: a failure leaves the old one intact' ($c -eq 1 -and (Get-FileHash $app).Hash -eq $h -and -not (Test-Path "$app.new")) "exit $c"
        }
        'hung' {
            Quiet; Up $app '--tray'
            Add-Type 'using System; using System.Runtime.InteropServices; public static class Z { [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h); }'
            $null = [Z]::NtSuspendProcess((Get-Process -Id @(Apps)[0].ProcessId).Handle)
            $new = "$box\new\SOURDOH.exe"; New-Item -ItemType Directory "$box\new" | Out-Null; Other $new
            $t = Get-Date; $c = Run $new '--install --quiet --no-launch' 50
            Check 'a copy that hangs is ended for the update' ($c -eq 0 -and (Get-FileHash $app).Hash -eq (Get-FileHash $other).Hash -and @(Apps).Count -eq 0) ('exit {0}, {1:0} s' -f $c, ((Get-Date) - $t).TotalSeconds)
        }
        'signout' {
            Quiet; Remove-Item "$inst\bin\yt-dlp.exe"; FakeTool "$inst\bin\yt-dlp.exe"
            Up $app ''
            $null = Run $app '--quick https://example.com/one'
            $run = { @(Mine | Where-Object { $_.Name -eq 'yt-dlp.exe' -and $_.CommandLine -match 'example.com' }).Count }
            Check 'a download runs' (Till 15 { (& $run) -eq 1 })
            Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
    delegate bool E(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(E e, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r);
    public static int SignOut(int pid) { int n = 0; foreach (uint m in new uint[] { 0x11, 0x16 }) EnumWindows((h, l) => { int p; GetWindowThreadProcessId(h, out p); IntPtr r; if (p == pid) { n++; SendMessageTimeout(h, m, (IntPtr)1, (IntPtr)unchecked((int)0x80000000), 2, 5000, out r); } return true; }, IntPtr.Zero); return n; }
}
'@
            $id = [int]@(Apps)[0].ProcessId; $n = [W]::SignOut($id)
            Check 'signing out closes SOURDOH' ($n -gt 0 -and (Till 10 { @(Apps).Count -eq 0 })) "$n messages"
            Check 'and its download' (Till 5 { (& $run) -eq 0 })
            $q = Json "$data\queue.json"
            Check 'the queue is saved and can continue' (@($q)[0].Status -in 'paused', 'queued' -and @($q)[0].Url -eq 'https://example.com/one') @($q)[0].Status
            Check 'the log says why' (Select-String "$data\logs\sourdoh-*.log" -Pattern 'signing out' -Quiet)
            Up $app '--tray'; $null = Run $app '--quick https://example.com/two'; $null = Till 15 { (& $run) -ge 1 }
            Stop-Process -Id @(Apps)[0].ProcessId -Force
            Check 'ending SOURDOH in Task Manager leaves nothing running' (Till 5 { @(Mine).Count -eq 0 })
        }
        # SOURDOH updates itself from a pretend GitHub; also tries the key and signing tools
        'selfupdate' {
            $root = Split-Path $PSScriptRoot -Parent; $s2 = "$box\source"; New-Item -ItemType Directory $s2 | Out-Null
            foreach ($x in 'src', 'assets', 'extension', 'build.ps1', 'README.md', 'CHANGELOG.md') { if (Test-Path "$root\$x") { Copy-Item "$root\$x" $s2 -Recurse } }
            $v1 = (Get-Item $Exe).VersionInfo; $v1 = "$($v1.FileMajorPart).$($v1.FileMinorPart).$($v1.FileBuildPart)"; $v2 = "$($v1.Substring(0, $v1.LastIndexOf('.'))).77"
            $p = "$s2\src\Program.cs"; [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace("Version(`"$v1.0`")", "Version(`"$v2.0`")"))
            $web = "$box\web"; $setup = "$web\download\v$v2\SOURDOHSetup-$v2.exe"; New-Item -ItemType Directory "$web\latest\download", (Split-Path $setup) | Out-Null
            & powershell -NoProfile -ExecutionPolicy Bypass -File "$s2\build.ps1" -Out "$s2\SOURDOH.exe" | Out-Null
            & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\build-setup.ps1" -Exe "$s2\SOURDOH.exe" -Out $setup | Out-Null
            $env:SOURDOH_KEY_PASSWORD = 'only for this test'; $kf = Join-Path ([IO.Path]::GetTempPath()) "sourdoh-test-$PID.sourdohkey"
            & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\new-update-key.ps1" -Key $kf -Header "$s2\src\UpdateKey.cs" | Out-Null
            $pub = [regex]::Match([IO.File]::ReadAllText("$s2\src\UpdateKey.cs"), '"([0-9a-f]{128})"').Groups[1].Value
            & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\sign-update.ps1" -Setup $setup -Key $kf -PublicKey $pub -Out "$web\latest\download\sourdoh-update.txt" | Out-Null
            Remove-Item Env:SOURDOH_KEY_PASSWORD; Remove-Item $kf -ErrorAction SilentlyContinue
            Check 'key and signed description are made' ((Test-Path "$web\latest\download\sourdoh-update.txt") -and $pub.Length -eq 128)
            $port = Get-Random -Minimum 42000 -Maximum 48000
            $srv = Start-Process python -ArgumentList "-m http.server $port --bind 127.0.0.1" -WorkingDirectory $web -PassThru -WindowStyle Hidden
            $env:SOURDOH_UPDATE_BASE = "http://127.0.0.1:$port"; $env:SOURDOH_UPDATE_KEY = $pub
            try {
                $run = $app; $d = $data; Quiet
                OldTool "$inst\bin\yt-dlp.exe" '2099.1.2'; Remove-Item "$inst\bin\ffprobe.exe"
                New-Item -ItemType Directory -Force $d | Out-Null
                $s = Json "$d\settings.json"; if (-not $s) { $s = [pscustomobject]@{} }
                $s | Add-Member Updates ([pscustomobject]@{ Auto = $true; Install = $true }) -Force; $s | Add-Member Bridge ([pscustomobject]@{ Port = $port + 1 }) -Force; $s | Add-Member UI ([pscustomobject]@{ DarkTheme = 'oled' }) -Force
                [IO.File]::WriteAllText("$d\settings.json", ($s | ConvertTo-Json -Depth 9))
                Start-Process $run -ArgumentList '--tray'
                Check 'it finds, checks and installs the new version by itself' (Till 75 { (Get-Item $run -ErrorAction SilentlyContinue).VersionInfo.FileVersion -eq "$v2.0" })
                Check 'and starts it again, once' (Till 20 { @(Apps $run).Count -eq 1 -and @(Mine | Where-Object { $_.ExecutablePath -like '*\update\*' }).Count -eq 0 })
                Check 'the new version knows it was updated' (Till 15 { $u = (Json "$d\settings.json").Updates; $u -and $u.Pending -eq '' -and $u.Last })
                Check 'the new version answers the browser extension' (Till 15 { try { (Invoke-RestMethod "http://127.0.0.1:$($port + 1)/api/ping" -TimeoutSec 3).version -like "$v2*" } catch { $false } })
                Start-Sleep 2; $null = Run $run '--exit'; $null = Till 15 { @(Apps $run).Count -eq 0 }
                Check 'the settings stayed' ((Json "$d\settings.json").UI.DarkTheme -eq 'oled')
                Check 'Windows lists the new version' ((Val "$reg\Uninstall\SOURDOH" DisplayVersion) -eq $v2)
                Check 'a newer yt-dlp stays, a missing program is put back' ((Get-Item "$inst\bin\yt-dlp.exe").VersionInfo.FileVersion -eq '2099.1.2' -and (Test-Path "$inst\bin\ffprobe.exe"))
                Check 'nothing of the swap is left' (-not (Get-ChildItem (Split-Path $run) | Where-Object { $_.Name -like "SOURDOH.exe.?*" }))
                Check 'no errors in the log' (-not (Select-String "$d\logs\sourdoh-*.log" -Pattern '\[error\]' -Quiet))
            } finally { Stop-Process -Id $srv.Id -Force -ErrorAction SilentlyContinue; Remove-Item Env:SOURDOH_UPDATE_BASE, Env:SOURDOH_UPDATE_KEY -ErrorAction SilentlyContinue }
        }
        'uninstall' {
            Quiet; Up $app '--tray'
            Set-Content "$data\history.json" '[]'
            $c = Run $app '--uninstall --quiet'
            Check 'uninstalls while it runs' ($c -eq 0 -and @(Apps).Count -eq 0) "exit $c"
            Check 'the program folder is gone at once' (-not (Test-Path $inst))
            Check 'shortcuts are gone' (-not (Test-Path "$box\StartMenu\SOURDOH.lnk") -and -not (Test-Path "$box\Desktop\SOURDOH.lnk"))
            Check 'Windows entries are gone' (-not (Val "$reg\Run" SOURDOH) -and -not (Test-Path "$reg\Uninstall\SOURDOH") -and -not (Test-Path "$reg\Classes\sourdoh") -and -not (Test-Path "$reg\Classes\SOURDOH.Media") -and -not (Test-Path "$reg\Classes\.mp4") -and -not (Test-Path "$reg\Classes\SystemFileAssociations\.mp4"))
            Check 'settings stay' (Test-Path "$data\settings.json")
            Check 'the moved exe is cleaned up' (Till 15 { -not (Get-ChildItem $env:TEMP -Filter 'SOURDOH-removed-*.tmp' | Where-Object { $oldTmp -notcontains $_.Name }) })
            Quiet
            Check 'installing again right after works, with the old settings' ((Test-Path $app) -and (Json "$data\settings.json").General.StartWithWindows)
            $busy = Start-Process "$inst\bin\deno.exe" 'eval "setTimeout(()=>{},25000)"' -PassThru -WindowStyle Hidden; Start-Sleep 1
            $c = Run $app '--uninstall --quiet'
            Check 'a program that still runs from the folder is no obstacle' ($c -eq 0 -and -not $busy.HasExited -and -not (Test-Path $inst)) "exit $c"
            Stop-Process -Id $busy.Id -Force -Confirm:$false; Quiet
            $c = Run $app '--uninstall --quiet --remove-data'
            Check 'uninstalling with the data removes both' ($c -eq 0 -and -not (Test-Path $inst) -and -not (Test-Path $data)) "exit $c"
        }
        'sardo' {
            $o = "$box\Programs\SARDO"; $od = "$box\AppData\SARDO"; New-Item -ItemType Directory $o, "$od\bin", "$box\StartMenu", "$box\Desktop" | Out-Null
            Copy-Item $Exe "$o\SARDO.exe"; 'StartMenu', 'Desktop' | ForEach-Object { Set-Content "$box\$_\SARDO.lnk" x }
            [IO.File]::WriteAllText("$od\settings.json", (@{ Download = @{ Folder = $saves }; UI = @{ DarkTheme = 'oled'; Accent = 'violet' }; Tools = @{ YtDlp = "$od\bin\yt-dlp.exe" } } | ConvertTo-Json))
            Set-Content "$od\queue.json" '[]'; Set-Content "$od\bin\yt-dlp.exe" x
            foreach ($k in "$old\Run", "$old\Uninstall\SARDO", "$old\Classes\sardo\shell\open\command") { New-Item $k -Force | Out-Null }
            Set-ItemProperty "$old\Run" SARDO "`"$o\SARDO.exe`" --tray"; Set-Item "$old\Classes\sardo\shell\open\command" "`"$o\SARDO.exe`" `"%1`""
            $env:SOURDOH_SETUP_AUTO = 'install'; $c = Run $Exe ''; Remove-Item Env:SOURDOH_SETUP_AUTO
            Check 'SARDO is updated to SOURDOH' ($c -eq 0 -and (Till 20 { @(Apps).Count -eq 1 })) "exit $c"
            Start-Sleep 2; $null = Run $app '--exit'; $null = Till 15 { @(Apps).Count -eq 0 }; $s = Json "$data\settings.json"
            Check 'settings, theme and tools moved over' ($s.UI.DarkTheme -eq 'oled' -and $s.UI.Accent -eq 'violet' -and $s.Tools.YtDlp -eq "$data\bin\yt-dlp.exe" -and (Test-Path "$data\bin\yt-dlp.exe") -and (Test-Path "$data\queue.json"))
            Check 'it still starts with Windows' ((Val "$reg\Run" SOURDOH) -like "*$app*")
            Check 'the old program and its entries are gone' (-not (Test-Path $o) -and -not (Test-Path "$box\StartMenu\SARDO.lnk") -and -not (Test-Path "$box\Desktop\SARDO.lnk") -and -not (Val "$old\Run" SARDO) -and -not (Test-Path "$old\Classes\sardo") -and -not (Test-Path "$old\Uninstall\SARDO"))
            Check 'the old data stays as a backup' (Test-Path "$od\settings.json")
        }
        default { throw "unknown part $Part" }
    }
} catch { Check 'unexpected' $false ($_.ToString() + ' ' + $_.InvocationInfo.PositionMessage) }
finally {
    Mine | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    foreach ($f in @(Get-ChildItem $box -Recurse -Filter settings.json -ErrorAction SilentlyContinue)) { $to = (Json $f.FullName).Download.Folder; if (-not "$to".StartsWith("$box\", 'OrdinalIgnoreCase')) { Check 'saves inside the test folder' $false "$($f.FullName): $to" } }
    $new = @(Strays | Where-Object { $before -notcontains $_ })
    Check 'nothing was left in the real Downloads folder' ((Test-Path $real) -and $new.Count -eq 0) ($new -join ', ')
    if ($script:bad) { if (Test-Path "$data\logs") { Get-Content "$data\logs\sourdoh-*.log" -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 25 | ForEach-Object { $script:lines += "      $_" } } } else { Start-Sleep 1; Remove-Item -LiteralPath $box -Recurse -Force -ErrorAction SilentlyContinue }
    Keys
    $script:lines += "TOTAL $Part`: $(@($script:lines | Where-Object { $_ -like 'PASS*' }).Count) passed, $($script:bad) failed"
    [IO.File]::WriteAllLines($Out, [string[]]$script:lines)
}
exit [int]($script:bad -gt 0)
