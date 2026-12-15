# Copies the newest build of the add-in's functions to your own folder. No administrator needed.
# Works only if IT installed the add-in with user updates allowed. Robot can stay open:
# the new version is used the next time you run the command.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '..\src\SteelConnections.RobotApp\bin\Release\net48'
$dst = Join-Path $env:LOCALAPPDATA 'SteelConnections\current'
$optIn = Join-Path $env:ProgramFiles 'SteelConnections\RobotAddIn\allow-user-updates.txt'
if (-not (Test-Path -LiteralPath (Join-Path $src 'SteelConnections.RobotApp.dll'))) { throw 'Build the solution in Release first.' }
if (-not (Test-Path -LiteralPath $optIn)) { throw 'User updates are not allowed on this PC. Ask IT to run install-admin.cmd and answer Y.' }
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item (Join-Path $src '*.dll'), (Join-Path $src '*.pdb') $dst -Force
"Updated: $dst"
