Steel Connections add-in for Autodesk Robot Structural Analysis 2027
====================================================================

What it is
  An in-house add-in, still in testing, that adds a steel connection design
  command to Robot's Add-Ins menu. It is two .NET Framework 4.8 DLLs. It has no
  service, driver, scheduled task or network access. The DLLs are not signed.

What the installer does
  1. Copies the two DLLs to C:\Program Files\SteelConnections\RobotAddIn
  2. Registers them with Microsoft's regasm.exe (/codebase /tlb), which adds COM
     entries under HKLM\SOFTWARE\Classes

How to install
  1. Close Robot.
  2. Right-click install-admin.cmd and choose "Run as administrator".
     Run it from a local disk: a Google Drive letter such as G: is usually not
     visible to a different administrator account.
  3. It should end with "INSTALLED". Warning RA0000 (unsigned assembly) is expected.

How to remove
  Close Robot and run uninstall-admin.cmd as administrator.
