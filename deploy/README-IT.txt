Steel Connections add-in for Autodesk Robot Structural Analysis 2027
====================================================================

What it is
  An in-house add-in, still in testing, that adds a steel connection design
  command to Robot's Add-Ins menu. It is a small .NET Framework 4.8 DLL that Robot
  loads, and an app folder with the actual functions (SteelConnections.RobotApp.dll)
  and the open source PDF library PDFsharp/MigraDoc 6.2.4 (MIT licence).
  It has no service, driver, scheduled task or network access. The DLLs are not signed.

What the installer does
  1. Copies the DLLs to C:\Program Files\SteelConnections\RobotAddIn
  2. Registers the small DLL with Microsoft's regasm.exe (/codebase /tlb), which adds
     COM entries under HKLM\SOFTWARE\Classes
  3. Asks whether users may update the add-in themselves (see below)

Updates: please decide this one knowingly
  If you answer N, only the files in Program Files are used and every new version
  needs an administrator.
  If you answer Y, the installer creates allow-user-updates.txt. The add-in then loads
  its functions from %LOCALAPPDATA%\SteelConnections\current when that folder contains
  them. This means unsigned code from a folder the user can write to runs inside
  Robot, with that user's rights. Do not run Robot as administrator on such a PC.
  It is meant for the developer's PC. For other users we suggest N.
  To switch it off later, delete allow-user-updates.txt.

How to install (also over an older version)
  1. Close Robot.
  2. Copy the whole folder to a local disk: a Google Drive letter such as G: is usually
     not visible to a different administrator account.
  3. Right-click install-admin.cmd, choose "Run as administrator" and answer Y or N.
  4. It should end with "INSTALLED". Warning RA0000 (unsigned assembly) is expected.

How to remove
  Close Robot and run uninstall-admin.cmd as administrator.
