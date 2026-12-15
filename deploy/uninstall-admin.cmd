@echo off
rem Removes the Steel Connections add-in for Robot 2027 from this PC.
rem Close Robot, then right-click this file and choose "Run as administrator".
setlocal
set "DST=%ProgramFiles%\SteelConnections\RobotAddIn"
set "REGASM=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\regasm.exe"

net session >nul 2>&1
if errorlevel 1 goto noadmin
if not exist "%DST%\SteelConnections.RobotAddIn.dll" goto notfound

"%REGASM%" "%DST%\SteelConnections.RobotAddIn.dll" /unregister /tlb
if errorlevel 1 goto failed
del /q "%DST%\SteelConnections.RobotAddIn.dll" "%DST%\SteelConnections.Core.dll" "%DST%\SteelConnections.RobotAddIn.tlb" "%DST%\allow-user-updates.txt" "%DST%\app\SteelConnections.RobotApp.dll" 2>nul
if exist "%DST%\SteelConnections.RobotAddIn.dll" goto failed
rem These only remove the folders if they are empty.
rmdir "%DST%\app" 2>nul
rmdir "%DST%" 2>nul
rmdir "%ProgramFiles%\SteelConnections" 2>nul
echo REMOVED.
pause
exit /b 0

:noadmin
echo This must be run as administrator. Nothing was changed.
pause
exit /b 1
:notfound
echo The add-in is not installed in "%DST%". Nothing was changed.
pause
exit /b 1
:failed
echo REMOVAL FAILED. Close Robot and run this again.
pause
exit /b 1
