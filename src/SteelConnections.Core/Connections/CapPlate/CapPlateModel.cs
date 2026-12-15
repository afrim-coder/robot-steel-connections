using SteelConnections.Core.Bolts;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.CapPlate;

/// <summary>
/// Column cap plate under a continuous beam: the column (RHS/SHS) is welded all round to a cap plate,
/// which is bolted with four bolts to the bottom flange of the beam running over the top.
///
///   x = along the beam, y = across the beam (horizontal), z = up.
///   Bolts at (±p/2, ±g/2). Cap plate Lp (x) × Bp (y) × tp.
/// Units: mm.
/// </summary>
public sealed record CapPlateGeometry(
    double Tp, double Lp, double Bp, SteelGrade PlateSteel,
    BoltSize Bolt, BoltGrade BoltGrade, double P, double G,
    double ColumnWeldThroat,
    BearingStiffenerPair? Stiffeners = null,
    double StiffenerWeldThroat = 4,
    bool ContactBearing = false,
    double? BeamEndDistance = null) : IConnectionGeometry
{
    /// <summary>True when the beam ends over the column (BeamEndDistance = column centre to beam end, mm).</summary>
    public bool IsBeamEnd => BeamEndDistance is not null;
    public double E1 => (Lp - P) / 2;          // plate end distance along beam
    public double E2Plate => (Bp - G) / 2;     // plate edge distance across beam

    public string Describe() =>
        $"Cap plate {Lp:0}×{Bp:0}×{Tp:0} {PlateSteel}, 4 × {Bolt} {BoltGrade} (p = {P:0}, g = {G:0}), " +
        $"column weld a = {ColumnWeldThroat:0}" +
        (Stiffeners is { } s ? $", web stiffeners 2 × {s.Bs:0}×{s.Ts:0}, stiffener welds a = {StiffenerWeldThroat:0}" : ", no web stiffeners") +
        (ContactBearing ? ", column end in full contact" : "") +
        (BeamEndDistance is { } e ? $", beam end {e:0} mm from the column centre" : "");
}

public sealed record CapPlateMembers(
    ISection Beam, SteelGrade BeamSteel,
    RhsSection Column, SteelGrade ColumnSteel);

/// <summary>
/// Forces for one combination, already in connection axes. Units N, N·mm.
/// </summary>
/// <param name="NColumn">Column axial force at the top, tension positive.</param>
/// <param name="Vx">Column shear along the beam.</param>
/// <param name="Vy">Column shear across the beam.</param>
/// <param name="MAboutY">Column moment bending in the beam's plane (vector along y): resisted with lever p.</param>
/// <param name="MAboutX">Column moment bending across the beam (vector along x): resisted with lever g.</param>
/// <param name="MBeam">Largest beam moment at the node (either side), for the web interaction check.</param>
/// <param name="VBeam">Largest beam shear Vz at the node (either side), for the moment-shear interaction.</param>
/// <param name="NBeam">Beam axial force at the node (abs max of both sides), currently informational.</param>
/// <param name="NOpposite">Axial force of a column on the OPPOSITE flange (column above when this cap plate is below, and
/// vice versa), compression negative; 0 when there is none. The part of the force that passes straight through the web
/// is checked as EN 1993-1-5 load type (b).</param>
public sealed record CapPlateForces(
    string CaseName, double NColumn, double Vx, double Vy, double MAboutY, double MAboutX,
    double MBeam, double VBeam = 0, double NBeam = 0, double NOpposite = 0);
