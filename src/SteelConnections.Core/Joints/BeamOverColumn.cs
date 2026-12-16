using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Loads;

namespace SteelConnections.Core.Joints;

public enum SectionShape { ISection, Box, Other }

/// <summary>Section dimensions in mm. R is the root (I) or corner (box) radius, 0 if the model has none.</summary>
public sealed record SectionSize(string Name, SectionShape Shape, double H, double B, double Tw, double Tf, double R);

/// <summary>
/// A bar meeting the node. Dx, Dy, Dz is the unit vector pointing from the node along the bar, z up.
/// Forces are Robot's end forces at the node, one set per ULS combination.
/// A bar that runs past the node gives two members with the same number: one part each way, with the forces just beside the node.
/// At is the place of the node along the bar, 0 at the start and 1 at the end.
/// Zx, Zy are the horizontal components of the bar's local z axis (needed for columns only).
/// Length is the length of the whole bar in mm, 0 if not known.
/// Spring is the stiffness of an elastic bar end for bending about local y, N·mm/rad. Null: no elastic end. NaN: elastic, but the value is not known.
/// </summary>
public sealed record JointMember(int Bar, bool NodeIsStart, double Dx, double Dy, double Dz,
    SectionSize Section, string Material, IReadOnlyList<ForceSet> Forces, double Zx = 0, double Zy = 0, double At = 0, bool Released = false,
    double Length = 0, double? Spring = null);

/// <summary>Forces on the joint for one combination. N and N·mm. Moments and shears keep Robot's signs.</summary>
public sealed record BeamOverColumnForces(string CaseName, double ColumnCompression,
    double ColumnVy, double ColumnVz, double ColumnMy, double ColumnMz,
    double BeamVzA, double BeamVzB, double BeamMyA, double BeamMyB, double OppositeCompression = 0)
{
    /// <summary>Largest absolute beam shear and moment on either side of the column.</summary>
    public double BeamVzMax => Math.Max(Math.Abs(BeamVzA), Math.Abs(BeamVzB));
    public double BeamMyMax => Math.Max(Math.Abs(BeamMyA), Math.Abs(BeamMyB));
}

/// <summary>
/// Recognises a beam that runs past a column or ends at it, with the column below the beam, on top of it, or both,
/// and collects the forces. Only geometry and statics here, no resistance checks.
/// </summary>
public sealed class BeamOverColumn
{
    private const double AlignmentTolerance = 0.01;   // sine of about 0.6 degrees

    public JointMember Column { get; }
    /// <summary>The column on the other side of the beam, or null.</summary>
    public JointMember? Opposite { get; }
    /// <summary>The column stands on the beam.</summary>
    public bool Above => Column.Dz > 0;
    public JointMember BeamA { get; }
    /// <summary>The beam part on the other side, or null if the beam ends on this column.</summary>
    public JointMember? BeamB { get; }
    public IReadOnlyList<BeamOverColumnForces> Forces { get; }
    public IReadOnlyList<string> Warnings { get; }

    private BeamOverColumn(JointMember column, JointMember? opposite, JointMember a, JointMember? b,
        IReadOnlyList<BeamOverColumnForces> forces, IReadOnlyList<string> warnings)
    { Column = column; Opposite = opposite; BeamA = a; BeamB = b; Forces = forces; Warnings = warnings; }

    /// <summary>The same joint seen from the other column.</summary>
    public BeamOverColumn FromOpposite() => new(Opposite!, Column, BeamA, BeamB, ForcesOn(Opposite!, Column, BeamA, BeamB), Warnings);

    /// <summary>With a column below and one above, Column is the lower one. Returns the joint, or null with the reason why this node is something else.</summary>
    /// <param name="framing">A beam that ends against this one at the column. Its shear also goes into the column.</param>
    public static BeamOverColumn? TryCreate(IReadOnlyList<JointMember> members, out string reason, JointMember? framing = null)
    {
        reason = "";
        var columns = members.Where(m => IsVertical(m)).ToList();
        var beams = members.Where(m => !IsVertical(m)).ToList();

        if (columns.Count is not (1 or 2)) return Fail($"expected one column at the node, or one below and one above, found {columns.Count}", out reason);
        var col = columns.OrderBy(m => m.Dz).First();
        var other = columns.Count == 2 ? columns.First(m => m != col) : null;
        if (other != null && (col.Dz > 0 || other.Dz < 0)) return Fail("both columns are on the same side of the beam", out reason);
        if (beams.Count is not (1 or 2)) return Fail($"expected one beam at the column, found {beams.Count} beam parts", out reason);
        var (a, b) = (beams[0], beams.Count == 2 ? beams[1] : null);
        if (beams.Any(m => Math.Abs(m.Dz) > AlignmentTolerance)) return Fail("the beam is not horizontal", out reason);
        if (b != null && Math.Abs(a.Dx * b.Dy - a.Dy * b.Dx) > AlignmentTolerance)
            return Fail("two beams meet at an angle on this column, at the same level. The model does not say which one runs on and which one stops", out reason);
        if (b != null && a.Dx * b.Dx + a.Dy * b.Dy > 0) return Fail("both beam parts are on the same side of the column", out reason);
        if (a.Section.Shape != SectionShape.ISection) return Fail($"the beam {a.Section.Name} is not an I-section", out reason);
        if (b != null && a.Section != b.Section) return Fail("the beam parts are not the same I-section", out reason);
        if (b != null && a.Material != b.Material) return Fail("the beam parts have different materials", out reason);

        var warnings = new List<string>();
        foreach (var c in col.Forces)
        {
            var fa = a.Forces.FirstOrDefault(f => f.CaseName == c.CaseName);
            var fb = b?.Forces.FirstOrDefault(f => f.CaseName == c.CaseName);
            if (fa is null || b != null && fb is null) return Fail($"the beam has no forces for {c.CaseName}", out reason);
            var up = other?.Forces.FirstOrDefault(f => f.CaseName == c.CaseName);
            if (other != null && up is null) return Fail($"the upper column has no forces for {c.CaseName}", out reason);

            // Statics: the columns must carry what the beam puts on the node.
            double fromBeam = Upward(a, fa) + (b is null ? 0 : Upward(b, fb!))
                + (framing?.Forces.FirstOrDefault(f => f.CaseName == c.CaseName) is { } extra ? Upward(framing, extra) : 0);
            double carried = Math.Sign(-col.Dz) * -c.N + (up?.N ?? 0);   // a column below pushes up, one above pushes down
            if (Math.Abs(fromBeam - carried) > Math.Max(1000, 0.01 * Math.Max(Math.Abs(c.N), Math.Abs(up?.N ?? 0))))
                warnings.Add($"{c.CaseName}: the beam shears give {fromBeam / 1e3:0.0} kN but the column{(other is null ? " carries" : "s carry")} {carried / 1e3:0.0} kN. Check for a load or support at the node.");
            foreach (var (m, f) in new[] { (col, c), (other, up) })
                if (f is { N: > 0 }) warnings.Add($"{c.CaseName}: uplift, {(other is null ? "the column" : $"column {m!.Bar}")} is in tension.");
        }
        return new BeamOverColumn(col, other, a, b, ForcesOn(col, other, a, b), warnings);
    }

    private static List<BeamOverColumnForces> ForcesOn(JointMember col, JointMember? other, JointMember a, JointMember? b) => col.Forces.Select(c =>
    {
        ForceSet? Of(JointMember? m) => m?.Forces.First(f => f.CaseName == c.CaseName);
        var (fa, fb) = (Of(a)!, Of(b));
        return new BeamOverColumnForces(c.CaseName, -c.N, c.Vy, c.Vz, c.My, c.Mz, fa.Vz, fb?.Vz ?? 0, fa.My, fb?.My ?? 0, -(Of(other)?.N ?? 0));
    }).ToList();

    // Support force the beam part needs at the node (beam local z up).
    private static double Upward(JointMember m, ForceSet f) => m.NodeIsStart ? f.Vz : -f.Vz;
    private static bool IsVertical(JointMember m) => Math.Abs(m.Dz) > 1 - AlignmentTolerance * AlignmentTolerance;
    private static BeamOverColumn? Fail(string why, out string reason) { reason = why; return null; }
}
