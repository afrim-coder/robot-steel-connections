@echo off
rem Installs the Steel Connections add-in for Robot 2027 for all users of this PC.
rem Right-click this file and choose "Run as administrator".
setlocal
set "SRC=%~dp0"
set "DST=%ProgramFiles%\SteelConnections\RobotAddIn"
set "REGASM=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\regasm.exe"

net session >nul 2>&1
if errorlevel 1 goto noadmin
if not exist "%REGASM%" goto noregasm
if not exist "%SRC%SteelConnections.RobotAddIn.dll" goto nofiles
if not exist "%SRC%SteelConnections.Core.dll" goto nofiles

if not exist "%DST%" mkdir "%DST%"
if errorlevel 1 goto failed
copy /y "%SRC%SteelConnections.RobotAddIn.dll" "%DST%\" >nul
if errorlevel 1 goto locked
copy /y "%SRC%SteelConnections.Core.dll" "%DST%\" >nul
if errorlevel 1 goto locked

"%REGASM%" "%DST%\SteelConnections.RobotAddIn.dll" /codebase /tlb
if errorlevel 1 goto failed

reg query "HKLM\SOFTWARE\Classes\SteelConnections.RobotAddIn\CLSID" >nul 2>&1
if errorlevel 1 goto failed

echo.
echo INSTALLED in "%DST%"
echo Warning RA0000 about an unsigned assembly is expected.
pause
exit /b 0

:noadmin
echo This must be run as administrator. Nothing was changed.
pause
exit /b 1
:noregasm
echo .NET Framework 4.8 (64-bit) was not found. Nothing was changed.
pause
exit /b 1
:nofiles
echo The add-in DLL files are missing next to this script. Nothing was changed.
pause
exit /b 1
:locked
echo Could not copy the files. Close Robot and run this again.
pause
exit /b 1
:failed
echo INSTALLATION FAILED. Please send the text above to the user.
pause
exit /b 1
