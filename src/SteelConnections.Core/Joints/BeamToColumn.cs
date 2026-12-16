using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Loads;

namespace SteelConnections.Core.Joints;

/// <summary>
/// Recognises one beam that ends square against a flange of an I or H column that runs on above and below the node,
/// or two equal beams in one line, one on each flange. Only geometry and statics here, no resistance checks.
/// </summary>
public sealed class BeamToColumn
{
    private const double AlignmentTolerance = 0.01;   // sine of about 0.6 degrees

    public JointMember ColumnBelow { get; }
    public JointMember ColumnAbove { get; }
    public JointMember Beam { get; }
    /// <summary>The beam on the other flange, or null.</summary>
    public JointMember? Opposite { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IEnumerable<JointMember> Beams => Opposite is null ? new[] { Beam } : new[] { Beam, Opposite };

    private BeamToColumn(JointMember below, JointMember above, JointMember beam, JointMember? opposite, IReadOnlyList<string> warnings)
    { ColumnBelow = below; ColumnAbove = above; Beam = beam; Opposite = opposite; Warnings = warnings; }

    /// <summary>Returns the joint, or null with the reason why this node is something else.</summary>
    public static BeamToColumn? TryCreate(IReadOnlyList<JointMember> members, out string reason)
    {
        reason = "";
        var columns = members.Where(m => Math.Abs(m.Dz) > 1 - AlignmentTolerance * AlignmentTolerance).OrderBy(m => m.Dz).ToList();
        var beams = members.Except(columns).ToList();
        if (columns.Count == 0) return Fail("there is no column at the node", out reason);
        if (columns.FirstOrDefault(m => m.Section.Shape != SectionShape.ISection) is { } other) return Fail($"the column {other.Section.Name} is not an I or H section", out reason);
        if (columns.Count != 2 || columns[0].Dz > 0 || columns[1].Dz < 0)
            return Fail("the column must run on above and below the beam. A column that stops here is a frame corner or a column top, which is not calculated yet", out reason);
        var (below, above) = (columns[0], columns[1]);
        if (below.Section != above.Section || below.Material != above.Material) return Fail("the column changes section or material here", out reason);
        if (beams.Count is not (1 or 2)) return Fail($"expected one beam, or one on each side of the column, found {beams.Count} beam parts", out reason);
        if (beams.Any(m => Math.Abs(m.Dz) > AlignmentTolerance)) return Fail("the beam is not horizontal", out reason);
        if (beams.FirstOrDefault(m => m.Section.Shape != SectionShape.ISection) is { } shape) return Fail($"the beam {shape.Section.Name} is not an I-section", out reason);
        if (beams.Count == 2)
        {
            if (beams[0].Bar == beams[1].Bar) return Fail("the beam runs on past the column", out reason);
            if (beams[0].Dx * beams[1].Dx + beams[0].Dy * beams[1].Dy > AlignmentTolerance * AlignmentTolerance - 1) return Fail("the two beams are not in one line", out reason);
            if (beams[0].Section != beams[1].Section || beams[0].Material != beams[1].Material) return Fail("the beams on the two sides have different sections or materials", out reason);
        }
        // Local z of an I-section lies in its web, so it points at a flange.
        foreach (var c in columns)
        {
            double length = Math.Sqrt(c.Zx * c.Zx + c.Zy * c.Zy);
            if (length < 0.995) return Fail("the column's local axes could not be read", out reason);
            double across = Math.Abs(c.Zx * beams[0].Dy - c.Zy * beams[0].Dx) / length;
            if (across > 1 - AlignmentTolerance) return Fail("the beam comes in at the web of the column. Only a beam at a flange is calculated", out reason);
            if (across > AlignmentTolerance) return Fail($"the beam meets the column flange at an angle of {Math.Asin(across) * 180 / Math.PI:0.#}°. Only square joints are calculated", out reason);
        }
        if (beams[0].Forces.Count == 0) return Fail("there are no ULS combinations", out reason);

        var warnings = new List<string>();
        static double Up(JointMember m, ForceSet f) => m.NodeIsStart ? f.Vz : -f.Vz;   // support force the beam needs at the node
        foreach (var f in beams[0].Forces)
        {
            ForceSet? Of(JointMember m) => m.Forces.FirstOrDefault(x => x.CaseName == f.CaseName);
            if (beams.Concat(columns).FirstOrDefault(m => Of(m) is null) is { } missing) return Fail($"bar {missing.Bar} has no forces for {f.CaseName}", out reason);
            double fromBeams = beams.Sum(m => Up(m, Of(m)!)), carried = Of(above)!.N - Of(below)!.N;
            if (Math.Abs(fromBeams - carried) > Math.Max(1000, 0.01 * Math.Max(Math.Abs(Of(below)!.N), Math.Abs(Of(above)!.N))))
                warnings.Add($"{f.CaseName}: the beam shears give {fromBeams / 1e3:0.0} kN but the column takes {carried / 1e3:0.0} kN here. Check for a load, a support or another bar at the node.");
        }
        return new BeamToColumn(below, above, beams[0], beams.Count == 2 ? beams[1] : null, warnings);
    }

    private static BeamToColumn? Fail(string why, out string reason) { reason = why; return null; }
}
