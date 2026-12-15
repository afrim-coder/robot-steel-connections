# Puts CalculiX (the FEM program the add-in starts) in your own folder. No administrator needed.
# Download both files yourself from the official site first:
#   https://www.dhondt.de/calculix_2.24_4win.zip
#   https://www.dhondt.de/gpl-2.0.txt
# then: powershell -ExecutionPolicy Bypass -File install-calculix.ps1 -Folder <folder with both files>
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$zip = Join-Path $Folder 'calculix_2.24_4win.zip'
$expected = '8C22C627A2E134B988121A9028A4B0C20FA9AA834448C94040C5CEFADEE49905'
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
if ($hash -ne $expected) { throw "This is not the tested file. SHA-256 is $hash, expected $expected." }

$dst = Join-Path $env:LOCALAPPDATA 'SteelConnections\calculix'
New-Item -ItemType Directory -Force $dst | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entry = $archive.GetEntry('calculix_2.24_4win/ccx_i4_static.exe')   # needs no other files
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $dst 'ccx.exe'), $true)
} finally { $archive.Dispose() }
Copy-Item -LiteralPath (Join-Path $Folder 'gpl-2.0.txt') (Join-Path $dst 'LICENSE-GPL-2.0.txt') -Force
@"
CalculiX CrunchiX (ccx) 2.24, free software under the GNU General Public License version 2 or later.
Started by the steel connections add-in as a separate program.

Download:  https://www.dhondt.de/calculix_2.24_4win.zip (ccx_i4_static.exe, renamed to ccx.exe)
SHA-256:   $expected (zip)
Source:    http://www.dhondt.de/ccx_2.24.src.tar.bz2
"@ | Set-Content -LiteralPath (Join-Path $dst 'README.txt') -Encoding UTF8
"Installed: $dst"
Get-FileHash (Join-Path $dst 'ccx.exe') | Format-List Hash
