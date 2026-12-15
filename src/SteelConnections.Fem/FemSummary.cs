using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Fem;

/// <summary>
/// Key FEM results and their checks: equivalent plastic strain against the 5 % limit
/// (EN 1993-1-5 Annex C.8 note / prEN 1993-1-14 practice), bolt forces against component resistances,
/// and the support reaction for an equilibrium check against Robot's column force.
/// </summary>
public sealed record FemSummary(
    double MaxDisplacement, int MaxDisplacementNode,
    double MaxVonMises, int MaxVonMisesNode,
    double MaxPlasticStrain,
    IReadOnlyList<(double Axial, double Shear)> BoltForces,
    Vec3 ColumnReaction)
{
    public const double PlasticStrainLimit = 0.05;

    public CheckResult PlasticStrainCheck() => new(
        "FEM: equivalent plastic strain", "EN 1993-1-5 Annex C.8 (5 % limit)",
        "εpl,max ≤ 5 %", $"{MaxPlasticStrain * 100:0.###} % ≤ 5 %",
        MaxPlasticStrain, PlasticStrainLimit, "-");

    public static FemSummary From(FrdResults frd, DatResults dat, double boltArea)
    {
        double maxU = 0; int maxUNode = 0;
        if (frd.Blocks.TryGetValue("DISP", out var disp))
            foreach (var kv in disp)
            {
                double u = Math.Sqrt(kv.Value[0] * kv.Value[0] + kv.Value[1] * kv.Value[1] + kv.Value[2] * kv.Value[2]);
                if (u > maxU) { maxU = u; maxUNode = kv.Key; }
            }

        double maxS = 0; int maxSNode = 0;
        if (frd.Blocks.TryGetValue("STRESS", out var stress))
            foreach (var kv in stress)
            {
                double s = FrdResults.VonMises(kv.Value);
                if (s > maxS) { maxS = s; maxSNode = kv.Key; }
            }

        // PEEQ rows: elem, integration point, value
        double maxPe = dat.Get("equivalent plastic strain", "SHELLS").Select(r => r[r.Length - 1]).DefaultIfEmpty(0).Max();

        // Bolt stress rows: elem, ip, sxx, syy, szz, sxy, sxz, syz (global axes; bolts along z)
        var bolts = dat.Get("stresses", "BOLTS").GroupBy(r => (int)r[0]).OrderBy(g => g.Key)
            .Select(g =>
            {
                double szz = g.Average(r => r[4]);
                double sxz = g.Average(r => r[6]), syz = g.Average(r => r[7]);
                return (szz * boltArea, Math.Sqrt(sxz * sxz + syz * syz) * boltArea);
            }).ToList();

        var rf = dat.Get("total force", "COLREF").LastOrDefault();
        var reaction = rf is { Length: >= 3 } ? new Vec3(rf[rf.Length - 3], rf[rf.Length - 2], rf[rf.Length - 1]) : default;

        return new FemSummary(maxU, maxUNode, maxS, maxSNode, maxPe, bolts, reaction);
    }
}
