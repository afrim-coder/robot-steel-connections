using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Joints;

/// <summary>Forces where one beam ends against another, for one combination. N and N·mm, with Robot's signs (N tension positive).</summary>
public sealed record BeamIntoBeamForces(string CaseName, double V, double N, double Vy, double My);

/// <summary>
/// Recognises a beam (secondary) that ends square against the side of a beam that runs on (primary), and
/// collects its end forces. Only geometry and statics here, no resistance checks.
/// </summary>
public sealed class BeamIntoBeam
{
    private const double AlignmentTolerance = 0.01;   // sine of about 0.6 degrees

    public JointMember Primary { get; }
    public JointMember Secondary { get; }
    public IReadOnlyList<BeamIntoBeamForces> Forces { get; }
    public IReadOnlyList<string> Warnings { get; }

    private BeamIntoBeam(JointMember primary, JointMember secondary, IReadOnlyList<BeamIntoBeamForces> forces, IReadOnlyList<string> warnings)
    { Primary = primary; Secondary = secondary; Forces = forces; Warnings = warnings; }

    /// <summary>Returns the joint, or null with the reason why this node is something else.</summary>
    public static BeamIntoBeam? TryCreate(IReadOnlyList<JointMember> members, out string reason)
    {
        reason = "";
        if (members.Any(m => Math.Abs(m.Dz) > AlignmentTolerance)) return Fail("not all bars at the node are horizontal beams", out reason);
        if (members.Count != 3) return Fail($"expected one beam running on and one beam ending against it, found {members.Count} beam parts", out reason);

        static double Dot(JointMember a, JointMember b) => a.Dx * b.Dx + a.Dy * b.Dy;
        static double Cross(JointMember a, JointMember b) => a.Dx * b.Dy - a.Dy * b.Dx;
        var s = members.FirstOrDefault(m => members.Where(o => o != m).ToList() is var o && Math.Abs(Cross(o[0], o[1])) < AlignmentTolerance && Dot(o[0], o[1]) < 0);
        if (s is null) return Fail("no two beam parts are in one line", out reason);
        var p = members.Where(m => m != s).ToList();
        if (Math.Abs(Dot(s, p[0])) > AlignmentTolerance)
        {
            double angle = Math.Acos(Math.Min(1, Math.Abs(Dot(s, p[0])))) * 180 / Math.PI;
            return Fail($"the beams meet at {angle:0.#}°. Only square joints are supported", out reason);
        }
        foreach (var m in members)
            if (m.Section.Shape != SectionShape.ISection) return Fail($"the beam {m.Section.Name} is not an I-section", out reason);
        if (p[0].Section != p[1].Section || p[0].Material != p[1].Material) return Fail("the beam that runs on changes section or material here", out reason);
        if (s.Forces.Count == 0) return Fail("there are no ULS combinations", out reason);

        var (forces, warnings) = (new List<BeamIntoBeamForces>(), new List<string>());
        foreach (var f in s.Forces)
        {
            var parts = p.Select(m => (Member: m, Force: m.Forces.FirstOrDefault(x => x.CaseName == f.CaseName))).ToList();
            if (parts.Any(x => x.Force is null)) return Fail($"the beam that runs on has no forces for {f.CaseName}", out reason);
            forces.Add(new(f.CaseName, f.Vz, f.N, f.Vy, f.My));

            // Statics: the primary's shear changes by what the secondary puts on it.
            double Up(JointMember m, double vz) => m.NodeIsStart ? vz : -vz;
            double rest = Up(s, f.Vz) + parts.Sum(x => Up(x.Member, x.Force!.Vz));
            if (Math.Abs(rest) > Math.Max(1000, 0.01 * Math.Abs(f.Vz)))
                warnings.Add($"{f.CaseName}: the beam shears at the node differ by {Math.Abs(rest) / 1e3:0.0} kN. Check for a load or support at the node.");
        }
        return new BeamIntoBeam(p[0], s, forces, warnings);
    }

    /// <summary>A beam that ends against another one at that beam's end, over a column. The caller has checked the geometry.</summary>
    internal static BeamIntoBeam AtCorner(JointMember primary, JointMember secondary) =>
        new(primary, secondary, secondary.Forces.Select(f => new BeamIntoBeamForces(f.CaseName, f.Vz, f.N, f.Vy, f.My)).ToList(), Array.Empty<string>());

    private static BeamIntoBeam? Fail(string why, out string reason) { reason = why; return null; }
}
