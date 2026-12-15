using System;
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
    double? BeamEndDistance = null,
    double SkewDeg = 0) : IConnectionGeometry   // beam axis rotated in plan against the column/plate axes
{
    /// <summary>True when the beam ends over the column (BeamEndDistance = column centre to beam end, mm).</summary>
    public bool IsBeamEnd => BeamEndDistance is not null;
    // Plate is square to the column; the bolt pattern (p along the beam, g across) follows the beam, rotated by SkewDeg.
    // Extent of the bolt pattern in plate axes (outermost bolt centres), equal to P and G when there is no skew.
    double Cos => Math.Cos(Math.Abs(SkewDeg) * Math.PI / 180);
    double Sin => Math.Sin(Math.Abs(SkewDeg) * Math.PI / 180);
    public double PAcross => P * Cos + G * Sin;   // along the plate length Lp
    public double GAcross => P * Sin + G * Cos;   // along the plate width Bp
    /// <summary>Clear distance measure for the bolt nearest the column: twice the larger plate-axis coordinate of the
    /// bolt that sits closest to the column (equals P without skew).</summary>
    public double PNearColumn
    {
        get
        {
            double best = double.MaxValue;
            foreach (var sy in new[] { -1, 1 })
            {
                double x = Math.Abs(P / 2 * Cos - sy * G / 2 * Sin), y = Math.Abs(P / 2 * Sin + sy * G / 2 * Cos);
                best = Math.Min(best, 2 * Math.Max(x, y));
            }
            return best;
        }
    }
    public double E1 => (Lp - PAcross) / 2;          // plate end distance (plate length direction)
    public double E2Plate => (Bp - GAcross) / 2;     // plate edge distance (plate width direction)

    public string Describe() =>
        $"Cap plate {Lp:0}×{Bp:0}×{Tp:0} {PlateSteel}, 4 × {Bolt} {BoltGrade} (p = {P:0}, g = {G:0}), " +
        $"column weld a = {ColumnWeldThroat:0}" +
        (Stiffeners is { } s ? $", web stiffeners 2 × {s.Bs:0}×{s.Ts:0}, stiffener welds a = {StiffenerWeldThroat:0}" : ", no web stiffeners") +
        (ContactBearing ? ", column end in full contact" : "") +
        (BeamEndDistance is { } e ? $", beam end {e:0} mm from the column centre" : "") +
        (SkewDeg != 0 ? $", beam skewed {Math.Abs(SkewDeg):0.#}° to the column (plate square to the column, bolts along the beam)" : "");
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
