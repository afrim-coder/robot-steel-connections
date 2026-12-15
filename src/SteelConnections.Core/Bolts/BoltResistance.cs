using System;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Bolts;

/// <summary>Position of a bolt relative to the load direction and plate edges, for bearing (EN 1993-1-8 Table 3.4).</summary>
public sealed record BoltPosition(
    bool IsEndBoltInLoadDirection,
    bool IsEdgeBoltPerpendicular,
    double E1, double E2, double P1, double P2);

/// <summary>Individual bolt resistances, EN 1993-1-8 §3.6.1 Table 3.4. Forces in N, lengths in mm, stresses in N/mm².</summary>
public sealed class BoltResistance
{
    private readonly BoltSize _size;
    private readonly BoltGrade _grade;
    private readonly NationalAnnex _na;

    public BoltResistance(BoltSize size, BoltGrade grade, NationalAnnex na)
    { _size = size; _grade = grade; _na = na; }

    /// <summary>Shear resistance per shear plane, Fv,Rd.</summary>
    public CheckResult Shear(double fvEd, bool shearPlaneThroughThread = true)
    {
        double alphaV = shearPlaneThroughThread ? _grade.AlphaVThreaded : 0.6;
        double area = shearPlaneThroughThread ? _size.As : _size.A;
        double rd = alphaV * _grade.Fub * area / _na.GammaM2;
        return new CheckResult(
            $"Bolt shear ({_size} {_grade})", "EN 1993-1-8 Table 3.4",
            "Fv,Rd = αv · fub · A / γM2",
            $"{alphaV:0.##} · {_grade.Fub:0} · {area:0.#} / {_na.GammaM2:0.00}",
            fvEd, rd, "N");
    }

    /// <summary>Tension resistance, Ft,Rd.</summary>
    public CheckResult Tension(double ftEd, bool countersunk = false)
    {
        double k2 = countersunk ? 0.63 : 0.9;
        double rd = k2 * _grade.Fub * _size.As / _na.GammaM2;
        return new CheckResult(
            $"Bolt tension ({_size} {_grade})", "EN 1993-1-8 Table 3.4",
            "Ft,Rd = k2 · fub · As / γM2",
            $"{k2:0.##} · {_grade.Fub:0} · {_size.As:0.#} / {_na.GammaM2:0.00}",
            ftEd, rd, "N");
    }

    /// <summary>Punching shear resistance of the plate under the head or nut, Bp,Rd.</summary>
    public CheckResult PunchingShear(double ftEd, double tp, double fuPlate)
    {
        double rd = 0.6 * Math.PI * _size.Dm * tp * fuPlate / _na.GammaM2;
        return new CheckResult(
            $"Punching shear ({_size}, tp = {tp:0.#} mm)", "EN 1993-1-8 Table 3.4",
            "Bp,Rd = 0.6 · π · dm · tp · fu / γM2",
            $"0.6 · π · {_size.Dm:0.#} · {tp:0.#} · {fuPlate:0} / {_na.GammaM2:0.00}",
            ftEd, rd, "N");
    }

    /// <summary>Bearing resistance on a plate of thickness t, Fb,Rd.</summary>
    public CheckResult Bearing(double fbEd, double t, double fuPlate, BoltPosition pos)
    {
        double d0 = _size.D0;
        double alphaD = pos.IsEndBoltInLoadDirection ? pos.E1 / (3 * d0) : pos.P1 / (3 * d0) - 0.25;
        double alphaB = Math.Min(Math.Min(alphaD, _grade.Fub / fuPlate), 1.0);

        double k1Inner = 1.4 * pos.P2 / d0 - 1.7;
        double k1 = pos.IsEdgeBoltPerpendicular
            ? Math.Min(Math.Min(2.8 * pos.E2 / d0 - 1.7, k1Inner), 2.5)
            : Math.Min(k1Inner, 2.5);
        // Single row perpendicular to load: p2 not applicable.
        if (pos.P2 <= 0) k1 = pos.IsEdgeBoltPerpendicular ? Math.Min(2.8 * pos.E2 / d0 - 1.7, 2.5) : 2.5;
        k1 = Math.Max(k1, 0);
        alphaB = Math.Max(alphaB, 0);

        double rd = k1 * alphaB * fuPlate * _size.D * t / _na.GammaM2;
        return new CheckResult(
            $"Bearing ({_size}, t = {t:0.#} mm)", "EN 1993-1-8 Table 3.4",
            "Fb,Rd = k1 · αb · fu · d · t / γM2",
            $"{k1:0.###} · {alphaB:0.###} · {fuPlate:0} · {_size.D:0} · {t:0.#} / {_na.GammaM2:0.00}",
            fbEd, rd, "N");
    }

    /// <summary>Combined shear and tension interaction (EN 1993-1-8 Table 3.4). Returns utilization as Ed/Rd with Rd = 1.</summary>
    public CheckResult CombinedShearTension(double fvEd, double ftEd, bool shearPlaneThroughThread = true)
    {
        double fvRd = Shear(0, shearPlaneThroughThread).Rd;
        double ftRd = Tension(0).Rd;
        double u = fvEd / fvRd + ftEd / (1.4 * ftRd);
        return new CheckResult(
            $"Bolt shear + tension ({_size} {_grade})", "EN 1993-1-8 Table 3.4",
            "Fv,Ed / Fv,Rd + Ft,Ed / (1.4 · Ft,Rd) ≤ 1.0",
            $"{fvEd:0} / {fvRd:0} + {ftEd:0} / (1.4 · {ftRd:0})",
            u, 1.0, "-");
    }
}
