using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.EndPlate;

/// <summary>
/// Bolted end plate, beam to column flange (major axis), flush or extended, unstiffened column.
///
/// Vertical positions are measured downwards from the TOP of the beam (mm). The end plate extends
/// ExtTop above and ExtBottom below the beam. Every bolt row has 2 bolts at gauge W (horizontal).
/// </summary>
public sealed record EndPlateGeometry(
    double Tp, double Bp, double ExtTop, double ExtBottom, SteelGrade PlateSteel,
    BoltSize Bolt, BoltGrade BoltGrade, double W, IReadOnlyList<double> RowsFromBeamTop,
    double FlangeWeldThroat, double WebWeldThroat)
{
    public double Hp(double beamH) => beamH + ExtTop + ExtBottom;
    public bool IsExtended => ExtTop > 0 || ExtBottom > 0;

    public string Describe(double beamH) =>
        $"End plate {Hp(beamH):0}×{Bp:0}×{Tp:0} {PlateSteel} ({(IsExtended ? "extended" : "flush")}), " +
        $"{RowsFromBeamTop.Count} rows × 2 {Bolt} {BoltGrade}, gauge w = {W:0}, rows at " +
        string.Join(" / ", RowsFromBeamTop.Select(r => r.ToString("0"))) + " mm from beam top, " +
        $"flange welds a = {FlangeWeldThroat:0}, web welds a = {WebWeldThroat:0}";

    /// <summary>The same joint seen upside down, so that sagging can be treated as hogging.</summary>
    public EndPlateGeometry Flipped(double beamH) => this with
    {
        ExtTop = ExtBottom, ExtBottom = ExtTop,
        RowsFromBeamTop = RowsFromBeamTop.Select(r => beamH - r).OrderBy(r => r).ToList()
    };
}

public sealed record EndPlateMembers(
    ISection Beam, SteelGrade BeamSteel, ISection Column, SteelGrade ColumnSteel,
    double BeamLength, bool FrameBraced = false);

/// <summary>Forces at the joint for one combination. N, N·mm.</summary>
/// <param name="Mb">Beam end moment at the column face, hogging (tension at top) positive.</param>
/// <param name="Vb">Beam end shear.</param>
/// <param name="Nb">Beam axial force, tension positive.</param>
/// <param name="MbOther">Moment of a beam on the opposite column flange (same sign convention), 0 for one-sided joints.</param>
/// <param name="NColumn">Column axial force just below the joint, tension positive (for kwc).</param>
/// <param name="MColumn">Column moment just below the joint (for kwc).</param>
public sealed record EndPlateForces(string CaseName, double Mb, double Vb, double Nb,
    double MbOther = 0, double NColumn = 0, double MColumn = 0);

/// <summary>Effective design resistance of one bolt row and what limits it.</summary>
public sealed record RowResistance(int Index, double FromBeamTop, double LeverArm, double Ft, string LimitedBy);

public sealed record EndPlateCapacity(
    double MjRd, double Z, IReadOnlyList<RowResistance> Rows,
    double VwpRd, double FcWcRd, double FcFbRd, double Beta,
    double SjIni, string Classification, string Notes);
