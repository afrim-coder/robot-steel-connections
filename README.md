# Robot steel connections

Add-in for Autodesk Robot Structural Analysis 2027 that designs steel connections to
EN 1993-1-8, Netherlands National Annex first. It reads end forces from the Robot model,
finds the governing ULS combination for each check, and writes a full PDF calculation report.

## Layout

| Project | Target | Purpose |
|---|---|---|
| `src/SteelConnections.Core` | netstandard2.0 | Calculation engine. No Robot dependency. |
| `src/SteelConnections.RobotAddIn` | net48, x64, COM | Small, stable shim that Robot loads. Changing it needs a reinstall by IT. |
| `src/SteelConnections.RobotApp` | net48, x64 | Model reader, windows, design. Compiles in the Core sources. Can be updated without IT. |
| `src/SteelConnections.Reporting` | netstandard2.0 | PDF report (PDFsharp-MigraDoc 6.2.4, the last MIT release: do not upgrade). Also compiled into the app. |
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

1. Embed the type library, which Robot's Add-ins Manager reads from the DLL (repeat after every build):
   `powershell -NoProfile -ExecutionPolicy Bypass -File tools\embed-typelib.ps1 -Dll <path to SteelConnections.RobotAddIn.dll>`
2. Put `SteelConnections.RobotAddIn.dll` next to the scripts in `deploy` and all DLLs of `SteelConnections.RobotApp` in an
   `app` folder there, close Robot and run `install-admin.cmd` as administrator.
   Per-user registration (HKCU) was tried on Robot 2027 and the Add-ins Manager ignored it.
3. Robot ▸ Add-Ins ▸ Add-ins Manager: browse with `...` to
   `C:\Program Files\SteelConnections\RobotAddIn\SteelConnections.RobotAddIn.dll`, then press **Add**.
4. Select a node, run **Steel connection design (EN 1993-1-8)...**

## Update without IT

If IT answered Y to user updates, build in Release and run `tools\update-my-addin.ps1`. Robot can stay open.
The last run is logged in `%LOCALAPPDATA%\SteelConnections\last-run.log`.

## Status

- [x] NL partial factors, steel grades, bolt grades and sizes
- [x] Bolt shear, tension, bearing, punching, interaction; fillet welds (simplified and directional)
- [x] Governing combination per check
- [x] Add-in skeleton and model reader (manual ULS combinations)
- [x] PDF report, window with drawings, FEM for cap plates and Platform T (CalculiX)
- [x] Connection types found from the selected node: cap plate under a continuous beam, pinned column base plate
- [ ] Other connection types, code combinations

## FEM calculation

**Run FEM** calculates a cap plate or a Platform T with yielding steel and shows displacement, stress and plastic strain in colour.
It starts [CalculiX](https://www.dhondt.de) (GPL, a separate program) from `%LOCALAPPDATA%\SteelConnections\calculix\ccx.exe`.
Install it with `tools/install-calculix.ps1`, or set `STEELCONNECTIONS_CCX` to another `ccx.exe`.

- Solid elements, about 15 mm. Beam and plate touch through compression-only contact without friction. Bolts are elastic, not tightened, and sit in normal holes: they carry shear after the clearance is used up.
- Welds and root radii are not modelled. Use the component checks for welds.
- `FEM_LOAD` (`uplift`, `moment`), `FEM_FITTED=fitted` and `FEM_MU` (friction) give the comparison runs behind the prying force in the bolt checks.
- The limit is 5 % plastic strain (EN 1993-1-5 Annex C.8). Close to failure the strain value is approximate.
- Platform T: both beams, the plates and the bolts. The bolts start against the hole edges, so the beam does not drop first. The shear of the design acts on the cut end of the beam, with Robot's moment for a moment connection and without moment at the bolts for a hinge. The beam that runs on is held at both cuts, without bending of its own. Notch stiffeners and a web doubler are not in it.
- A new type needs a mesher that returns a `FemModel`; `FemSolver`, the colours and the reports work with any of them.
- `PlatformTFemTests` runs node 20 as a hinge and as a moment connection. `FEM_SIZE` sets the element size.
- `CapPlateFemRunTests` runs node 22 when CalculiX is installed. `FEM_SIZE` sets the element size and `FEM_CASE` (`bare`, `m24`, `heb260`) another connection.
