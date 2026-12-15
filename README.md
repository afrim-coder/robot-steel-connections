# Robot steel connections

Add-in for Autodesk Robot Structural Analysis 2027 that designs steel connections to
EN 1993-1-8, Netherlands National Annex first. It reads end forces from the Robot model,
finds the governing ULS combination for each check, and writes a full PDF calculation report.

## Layout

| Project | Target | Purpose |
|---|---|---|
| `src/SteelConnections.Core` | netstandard2.0 | Calculation engine. No Robot dependency. |
| `src/SteelConnections.RobotAddIn` | net48, x64, COM | Robot add-in: menu command, model reader, UI. |
| `tests/SteelConnections.Core.Tests` | net8.0 | Unit tests against hand calculations and worked examples. |

## Build (Windows, Robot 2027 installed)

```
dotnet build RobotSteelConnections.sln -c Release
dotnet test tests/SteelConnections.Core.Tests
```

The add-in references `Interop.RobotOM.dll` from
`C:\Program Files\Autodesk\Robot Structural Analysis Professional 2027\Exe`.
Override with `-p:RobotExeDir=...` if Robot is installed elsewhere.

## Install into Robot

1. As administrator: `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\regasm.exe /codebase src\SteelConnections.RobotAddIn\bin\Release\net48\SteelConnections.RobotAddIn.dll`
2. Robot ▸ Add-ins ▸ Add-in Manager ▸ Add `SteelConnections.RobotAddIn`.
3. Select a node, run **Steel connection design (EN 1993-1-8)...**

## Status

- [x] NL partial factors, steel grades, bolt grades and sizes
- [x] Bolt shear, tension, bearing, punching, interaction; fillet welds (simplified and directional)
- [x] Governing combination per check
- [x] Add-in skeleton and model reader (manual ULS combinations)
- [ ] Code combinations, end plate connection (component method), PDF report
