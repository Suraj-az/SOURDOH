<#
  Writes sourdoh-update.txt, the signed description of a release that SOURDOH reads when it looks for updates
  (format: src\Updates.cs). Upload it to the GitHub release together with the setup.

    powershell -ExecutionPolicy Bypass -File tools\sign-update.ps1 -Setup dist\SOURDOHSetup-1.2.0.exe -Key "D:\Safe place\sourdoh.sourdohkey"

  Asks for the passphrase of the key. Refuses a key that doesn't belong to src\UpdateKey.cs.
  Windows PowerShell 5.1; keep this file ASCII-only.
#>
param([Parameter(Mandatory)] [string]$Setup, [Parameter(Mandatory)] [string]$Key, [string]$Out = '', [string]$PublicKey = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'update-key-file.ps1')
$file = Get-Item -LiteralPath $Setup
if ($file.Name -notmatch '^SOURDOHSetup-((0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4}))\.exe$') { throw 'The setup must be called SOURDOHSetup-<version>.exe' }
$version = $Matches[1]
$inside = $file.VersionInfo
if ("$($inside.FileMajorPart).$($inside.FileMinorPart).$($inside.FileBuildPart)" -ne $version) { throw "The setup is version $($inside.FileVersion), its name says $version" }
if (-not $PublicKey) {
    if ([IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\src\UpdateKey.cs')) -notmatch 'Public = "([0-9a-f]{128})";') { throw 'src\UpdateKey.cs has no key. Run tools\new-update-key.ps1 first.' }
    $PublicKey = $Matches[1]
}
if (-not $Out) { $Out = Join-Path $file.DirectoryName 'sourdoh-update.txt' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)

$hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$body = "sourdoh-update 1`nversion $version`nsize $($file.Length)`nsha256 $hash`n"
$blob = Read-KeyFile (Resolve-Path -LiteralPath $Key).Path (Read-KeyPassword)
try {
    if ((Get-PublicHex $blob) -cne $PublicKey) { throw "This key doesn't belong to src\UpdateKey.cs; no installed SOURDOH would accept the update." }
    $cng = [Security.Cryptography.CngKey]::Import($blob, [Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
    $ecdsa = New-Object Security.Cryptography.ECDsaCng($cng)
    $digest = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes($body))
    $signature = $ecdsa.SignHash($digest)
    if (-not $ecdsa.VerifyHash($digest, $signature)) { throw 'The signature could not be verified' }
} finally { [Array]::Clear($blob, 0, $blob.Length) }
[IO.File]::WriteAllText($Out, $body + 'signature ' + (-join ($signature | ForEach-Object { $_.ToString('x2') })) + "`n")
Write-Host "Wrote $Out for SOURDOH $version"
