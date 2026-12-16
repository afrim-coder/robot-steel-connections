using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Components;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Welds;

namespace SteelConnections.Core.Connections.EndPlate;

/// <summary>
/// Moment resistance and stiffness of a bolted end plate, beam to column flange, by the component method of
/// EN 1993-1-8 §6.2.7 and §6.3 (unstiffened column web, column continuous above and below the joint).
/// Hogging: tension at the beam top. Rows down to mid-depth of the beam are tension rows; lower rows carry shear only.
/// </summary>
public static class EndPlateChecks
{
    private const double E = 210000;

    /// <summary>One T-stub zone: m, e and the effective lengths for a row alone and as part of a group.</summary>
    private sealed record Zone(double M, double E, double Cp, double Nc,
        double GroupEndCp, double GroupEndNc, double GroupInnerCp, double GroupInnerNc, bool CanGroup);

    public static EndPlateCapacity Capacity(EndPlateMembers mem, EndPlateGeometry g, EndPlateForces f, NationalAnnex na,
        List<CheckResult>? log = null)
    {
        var b = mem.Beam; var c = mem.Column;
        double fyb = mem.BeamSteel.Fy(b.Tf), fyc = mem.ColumnSteel.Fy(c.Tf), fycw = mem.ColumnSteel.Fy(c.Tw);
        double fyp = g.PlateSteel.Fy(g.Tp);
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);
        double ftRow = 2 * bolt.Tension(0).Rd;
        double af = g.FlangeWeldThroat * Math.Sqrt(2), aw = g.WebWeldThroat * Math.Sqrt(2);
        double zc = b.H - b.Tf / 2;                                  // centre of compression: beam bottom flange
        var rows = g.RowsFromBeamTop.OrderBy(r => r).ToList();
        var tension = rows.Where(r => r <= b.H / 2).ToList();
        int n = tension.Count;
        double[] h = tension.Select(r => zc - r).ToArray();

        // --- Column flange zones (Table 6.4, unstiffened, rows away from the column end)
        double mc = (g.W - c.Tw) / 2 - 0.8 * c.R, ec = (c.B - g.W) / 2;
        // --- End plate zones (Table 6.6)
        double mp = (g.W - b.Tw) / 2 - 0.8 * aw, ep = (g.Bp - g.W) / 2;

        Zone ColumnZone(int i) => new(mc, ec, 2 * Math.PI * mc, 4 * mc + 1.25 * ec,
            0, 2 * mc + 0.625 * ec, 0, 0, true);
        Zone PlateZone(int i)
        {
            double r = tension[i];
            if (r < 0)
            {   // extended row above the tension flange: alone only
                double mx = -r - 0.8 * af, ex = g.ExtTop + r;
                double cp = Math.Min(2 * Math.PI * mx, Math.Min(Math.PI * mx + g.W, Math.PI * mx + 2 * ep));
                double nc = Math.Min(Math.Min(4 * mx + 1.25 * ex, ep + 2 * mx + 0.625 * ex), Math.Min(0.5 * g.Bp, 0.5 * g.W + 2 * mx + 0.625 * ex));
                return new Zone(mx, ex, cp, nc, 0, 0, 0, 0, false);
            }
            bool firstBelow = tension.Where(x => x > 0).DefaultIfEmpty(double.NaN).First() == r;
            if (firstBelow)
            {
                double m2 = r - b.Tf - 0.8 * af;
                double alpha = Alpha(mp / (mp + ep), m2 / (mp + ep));
                return new Zone(mp, ep, 2 * Math.PI * mp, alpha * mp, 0, alpha * mp - (2 * mp + 0.625 * ep), 0, 0, true);
            }
            return new Zone(mp, ep, 2 * Math.PI * mp, 4 * mp + 1.25 * ep, 0, 2 * mp + 0.625 * ep, 0, 0, true);
        }

        // Effective lengths of a group of rows i..j (contiguous); null when the group is not allowed.
        (double L1, double L2)? GroupLeff(Func<int, Zone> zone, int i, int j, bool plate)
        {
            if (plate && (tension[i] < 0)) return null;     // the extended row never groups with rows below the flange
            double cp = 0, nc = 0;
            for (int k = i; k <= j; k++)
            {
                var z = zone(k);
                double pUp = k > i ? tension[k] - tension[k - 1] : 0, pDown = k < j ? tension[k + 1] - tension[k] : 0;
                bool end = k == i || k == j;
                if (end)
                {
                    double p = k == i ? pDown : pUp;
                    cp += Math.PI * z.M + p;
                    nc += z.GroupEndNc + 0.5 * p;
                }
                else
                {
                    double p = (pUp + pDown) / 2;
                    cp += 2 * p; nc += p;
                }
            }
            return (Math.Min(cp, nc), nc);
        }

        double Tstub(Zone z, double l1, double l2, double t, double fy, double ftTotal) =>
            TStub.Resistance(l1, l2, t, fy, z.M, z.E, ftTotal, na).Rd;

        double avc = c.AvZ;
        double beta = f.Mb == 0 ? 1 : Math.Min(2, Math.Abs(1 - f.MbOther / f.Mb));   // Table 5.4 (approximate)
        // ω from Table 6.3 for the actual β
        double Omega(double beff)
        {
            double x = beff * c.Tw / avc;
            double w1 = 1 / Math.Sqrt(1 + 1.3 * x * x), w2 = 1 / Math.Sqrt(1 + 5.2 * x * x);
            return beta <= 0.5 ? 1 : beta <= 1 ? w1 + 2 * (1 - beta) * (1 - w1) : w1 + (beta - 1) * (w2 - w1);
        }

        var ft = new double[n];
        var limitedBy = new string[n];
        for (int i = 0; i < n; i++)
        {
            var cz = ColumnZone(i); var pz = PlateZone(i);
            double cf1 = Math.Min(cz.Cp, cz.Nc), pf1 = Math.Min(pz.Cp, pz.Nc);
            var cand = new List<(double F, string Why)>
            {
                (Tstub(cz, cf1, cz.Nc, c.Tf, fyc, ftRow), "column flange in bending"),
                (Tstub(pz, pf1, pz.Nc, g.Tp, fyp, ftRow), "end plate in bending"),
                (Omega(cf1) * cf1 * c.Tw * fycw / na.GammaM0, "column web in tension"),
            };
            if (tension[i] > b.Tf) cand.Add((pf1 * b.Tw * mem.BeamSteel.Fy(b.Tw) / na.GammaM0, "beam web in tension"));
            var best = cand.OrderBy(x => x.F).First();
            ft[i] = best.F; limitedBy[i] = best.Why;

            // groups ending at row i
            for (int k = 0; k < i; k++)
            {
                double prev = 0; for (int q = k; q < i; q++) prev += ft[q];
                int nb = i - k + 1;
                var gc = GroupLeff(ColumnZone, k, i, false);
                if (gc is { } lc)
                {
                    Limit(Tstub(ColumnZone(i), lc.L1, lc.L2, c.Tf, fyc, nb * ftRow) - prev, $"column flange, group of rows {k + 1}–{i + 1}");
                    Limit(Omega(lc.L1) * lc.L1 * c.Tw * fycw / na.GammaM0 - prev, $"column web in tension, group of rows {k + 1}–{i + 1}");
                }
                var gp = GroupLeff(PlateZone, k, i, true);
                if (gp is { } lp)
                {
                    Limit(Tstub(PlateZone(i), lp.L1, lp.L2, g.Tp, fyp, nb * ftRow) - prev, $"end plate, group of rows {k + 1}–{i + 1}");
                    Limit(lp.L1 * b.Tw * mem.BeamSteel.Fy(b.Tw) / na.GammaM0 - prev, $"beam web in tension, group of rows {k + 1}–{i + 1}");
                }
            }
            void Limit(double value, string why) { if (value < ft[i]) { ft[i] = Math.Max(0, value); limitedBy[i] = why; } }
        }

        // --- Compression side and web panel
        // Beam flange and web in compression §6.2.6.7, with the shear reduction of EN 1993-1-1 §6.2.8 and the 20 % web
        // limit for beams deeper than 600 mm
        double vplb = b.AvZ * mem.BeamSteel.Fy(b.Tw) / (Math.Sqrt(3) * na.GammaM0);
        double rhoV = Math.Abs(f.Vb) > 0.5 * vplb ? Math.Pow(2 * Math.Abs(f.Vb) / vplb - 1, 2) : 0;
        double awb = b.Hw * b.Tw;
        double mcRd = (b.WplY - rhoV * awb * awb / (4 * b.Tw)) * fyb / na.GammaM0;
        double fcfb = mcRd / (b.H - b.Tf);
        if (b.H > 600) fcfb = Math.Min(fcfb, b.B * b.Tf * fyb / na.GammaM0 / 0.8);
        // §6.2.6.2(1): dispersion through the welds and the end plate, limited by the plate projection u below the flange
        double beffc = b.Tf + 5 * (c.Tf + c.R) + Math.Min(2 * af + 2 * g.Tp, af + g.Tp + g.ExtBottom);
        double dwc = c.H - 2 * (c.Tf + c.R);
        double lamP = 0.932 * Math.Sqrt(beffc * dwc * fycw / (E * c.Tw * c.Tw));
        double rho = lamP <= 0.72 ? 1 : (lamP - 0.2) / (lamP * lamP);
        double sigma = Math.Max(0, -f.NColumn) / c.A + Math.Abs(f.MColumn) * (c.H / 2 - c.Tf - c.R) / c.Iy;
        double kwc = sigma <= 0.7 * fycw ? 1 : 1.7 - sigma / fycw;
        double wc = Omega(beffc) * kwc * beffc * c.Tw * fycw;
        double fcwc = Math.Min(wc / na.GammaM0, rho * wc / na.GammaM1);
        double vwp = 0.9 * fycw * avc / (Math.Sqrt(3) * na.GammaM0);
        double fcLimit = Math.Min(Math.Min(fcfb, fcwc), beta > 1e-6 ? vwp / beta : double.MaxValue);
        string fcWhy = fcLimit == fcfb ? "beam flange and web in compression" : fcLimit == fcwc ? "column web in compression" : "column web panel in shear";

        // reduce lowest rows until the sum fits the compression side
        double sum = ft.Sum();
        for (int i = n - 1; i >= 0 && sum > fcLimit; i--)
        {
            double cut = Math.Min(ft[i], sum - fcLimit);
            ft[i] -= cut; sum -= cut; limitedBy[i] = fcWhy;
        }
        // §6.2.7.2(9): a row above 1.9·Ft,Rd limits the rows below to a triangular distribution
        for (int x = 0; x < n; x++)
            if (ft[x] > 0.95 * ftRow)   // > 1.9·Ft,Rd per bolt, two bolts per row
                for (int i = x + 1; i < n; i++)
                    if (ft[i] > ft[x] * h[i] / h[x]) { ft[i] = ft[x] * h[i] / h[x]; limitedBy[i] = $"plastic distribution limited by row {x + 1} (§6.2.7.2(9))"; }

        double mjRd = 0;
        var rowRes = new List<RowResistance>();
        for (int i = 0; i < n; i++) { mjRd += ft[i] * h[i]; rowRes.Add(new RowResistance(i + 1, tension[i], h[i], ft[i], limitedBy[i])); }

        // --- Stiffness §6.3
        double dc = dwc;
        double lb = g.Tp + c.Tf + 8 + 0.7 * g.Bolt.D;
        double kNum = 0, kDen = 0;
        for (int i = 0; i < n; i++)
        {
            var cz = ColumnZone(i); var pz = PlateZone(i);
            double l4 = Math.Min(cz.Cp, cz.Nc), l5 = Math.Min(pz.Cp, pz.Nc);
            double k3 = 0.7 * l4 * c.Tw / dc, k4 = 0.9 * l4 * Math.Pow(c.Tf, 3) / Math.Pow(cz.M, 3);
            double k5 = 0.9 * l5 * Math.Pow(g.Tp, 3) / Math.Pow(pz.M, 3), k10 = 1.6 * g.Bolt.As / lb;
            double keff = 1 / (1 / k3 + 1 / k4 + 1 / k5 + 1 / k10);
            kNum += keff * h[i] * h[i]; kDen += keff * h[i];
        }
        double zeq = kDen > 0 ? kNum / kDen : b.H - b.Tf;
        double keq = kDen / zeq;
        double k1 = 0.38 * avc / (Math.Max(beta, 0.01) * zeq), k2 = 0.7 * beffc * c.Tw / dc;
        double sj = E * zeq * zeq / (1 / k1 + 1 / k2 + 1 / keq);
        double ib = b.Iy, lbeam = Math.Max(mem.BeamLength, 1);
        double kb = mem.FrameBraced ? 8 : 25;
        string cls = sj >= kb * E * ib / lbeam ? "rigid" : sj <= 0.5 * E * ib / lbeam ? "nominally pinned" : "semi-rigid";
        double mpl = b.WplY * fyb / na.GammaM0;
        string strength = mjRd >= mpl ? "full strength" : mjRd <= 0.25 * mpl ? "nominally pinned (strength)" : "partial strength";

        string notes = $"z = {zeq:0} mm, β = {beta:0.##}, kwc = {kwc:0.##}, ρ = {rho:0.###}" + (rhoV > 0 ? $", Mc,Rd reduced for shear (ρV = {rhoV:0.###})" : "") + $". Compression limit {fcLimit / 1e3:0.0} kN ({fcWhy}).";
        return new EndPlateCapacity(mjRd, zeq, rowRes, vwp, fcwc, fcfb, beta, sj, $"{cls}, {strength}", notes);
    }

    public static IEnumerable<CheckResult> Run(EndPlateMembers mem, EndPlateGeometry g0, EndPlateForces f0, NationalAnnex na)
    {
        var b = mem.Beam; var c = mem.Column;
        bool sagging = f0.Mb < 0;
        var g = sagging ? g0.Flipped(b.H) : g0;
        var f = sagging ? f0 with { Mb = -f0.Mb, MbOther = -f0.MbOther } : f0;
        var cap = Capacity(mem, g, f, na);
        string side = sagging ? " (sagging, joint turned over)" : "";

        yield return new CheckResult("Joint moment resistance" + side, "EN 1993-1-8 §6.2.7.2 (6.25)",
            "Mj,Ed ≤ Mj,Rd = Σ hr · Ftr,Rd",
            string.Join("; ", cap.Rows.Select(r => $"row {r.Index}: h = {r.LeverArm:0} mm, Ft = {r.Ft / 1e3:0.0} kN ({r.LimitedBy})")) + ". " + cap.Notes,
            f.Mb, cap.MjRd, "N·mm");

        // Axial force (6.2.7.1(2)), only when above 5 % of Npl of the beam
        double npl = b.A * mem.BeamSteel.Fy(b.Tf) / na.GammaM0;
        if (Math.Abs(f.Nb) > 0.05 * npl)
        {
            double njRd = f.Nb > 0 ? cap.Rows.Count * 2 * new BoltResistance(g.Bolt, g.BoltGrade, na).Tension(0).Rd : npl;
            yield return new CheckResult("Moment and axial force interaction", "EN 1993-1-8 §6.2.7.1(2) (6.24)",
                "Mj,Ed / Mj,Rd + Nj,Ed / Nj,Rd ≤ 1", $"Nj,Rd = {njRd / 1e3:0} kN", f.Mb / cap.MjRd + Math.Abs(f.Nb) / njRd, 1, "");
        }

        // Shear: lower rows full Fv,Rd; tension rows 0.4/1.4 of it (Table 3.4 interaction at full tension)
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);
        double fv = bolt.Shear(0).Rd;
        var pos = new BoltPosition(false, true, 1e6, (g.Bp - g.W) / 2, 1e6, g.W);
        var posC = new BoltPosition(false, true, 1e6, (c.B - g.W) / 2, 1e6, g.W);
        double fb = Math.Min(bolt.Bearing(0, g.Tp, g.PlateSteel.Fu(g.Tp), pos).Rd, bolt.Bearing(0, c.Tf, mem.ColumnSteel.Fu(c.Tf), posC).Rd);
        double per = Math.Min(fv, fb);
        int nShear = g.RowsFromBeamTop.Count(r => r > b.H / 2), nTension = g.RowsFromBeamTop.Count - nShear;
        double vRd = 2 * nShear * per + 2 * nTension * 0.4 / 1.4 * per;
        yield return new CheckResult("Shear on the bolts", "EN 1993-1-8 Table 3.4, §6.2.2",
            "VRd = 2·n,s·min(Fv,Rd ; Fb,Rd) + 2·n,t·(0.4/1.4)·min(Fv,Rd ; Fb,Rd)",
            $"{nShear} shear rows, {nTension} tension rows, Fv,Rd = {fv / 1e3:0.0} kN, Fb,Rd = {fb / 1e3:0.0} kN", Math.Abs(f.Vb), vRd, "N");

        // Welds
        var wf = new FilletWeld(mem.BeamSteel, Math.Min(b.Tf, g.Tp), na);
        double fFlange = f.Mb / (b.H - b.Tf) + Math.Max(0, f.Nb) / 2;
        double lwf = 2 * b.B - b.Tw - 4 * g.FlangeWeldThroat;
        yield return wf.Simplified(fFlange / lwf, g.FlangeWeldThroat) with { Name = "Tension flange to end plate welds" };
        var ww = new FilletWeld(mem.BeamSteel, Math.Min(b.Tw, g.Tp), na);
        double lww = 2 * (b.H - 2 * b.Tf - 2 * b.R);
        yield return ww.Simplified(Math.Abs(f.Vb) / lww, g.WebWeldThroat) with { Name = "Web to end plate welds (shear)" };

        // Informative: stiffness and classification
        yield return new CheckResult($"Joint stiffness Sj,ini = {cap.SjIni / 1e9:0.0} MNm/rad: {cap.Classification} (informative)",
            "EN 1993-1-8 §6.3.1, §5.2.2", "Sj,ini = E·z²/Σ(1/ki)", cap.Notes, 0, double.PositiveInfinity, "");
    }

    public static IEnumerable<CheckResult> Detailing(EndPlateMembers mem, EndPlateGeometry g)
    {
        var b = mem.Beam; var c = mem.Column; double d0 = g.Bolt.D0;
        var rows = g.RowsFromBeamTop.OrderBy(r => r).ToList();
        double ep = (g.Bp - g.W) / 2;
        yield return D("Detailing: plate edge distance e", "EN 1993-1-8 Table 3.3", "e ≥ 1.2·d0", 1.2 * d0, ep);
        yield return D("Detailing: column flange edge distance", "EN 1993-1-8 Table 3.3", "(bc − w)/2 ≥ 1.2·d0", 1.2 * d0, (c.B - g.W) / 2);
        yield return D("Detailing: gauge w", "EN 1993-1-8 Table 3.3", "w ≥ 2.4·d0", 2.4 * d0, g.W);
        yield return D("Detailing: nuts clear of the beam web weld", "Fabrication", "w ≥ twb + 2·aw·√2 + dm",
            b.Tw + 2 * g.WebWeldThroat * Math.Sqrt(2) + g.Bolt.Dm, g.W);
        yield return D("Detailing: nuts clear of the column root", "Fabrication", "w ≥ twc + 2·rc + dm", c.Tw + 2 * c.R + g.Bolt.Dm, g.W);
        for (int i = 1; i < rows.Count; i++)
            yield return D($"Detailing: pitch rows {i}–{i + 1}", "EN 1993-1-8 Table 3.3", "p ≥ 2.2·d0", 2.2 * d0, rows[i] - rows[i - 1]);
        double top = -g.ExtTop, bottom = b.H + g.ExtBottom;
        yield return D("Detailing: top end distance", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, rows[0] - top);
        yield return D("Detailing: bottom end distance", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, bottom - rows[rows.Count - 1]);
        double clear = g.FlangeWeldThroat * Math.Sqrt(2) + g.Bolt.Dm / 2;
        foreach (var r in rows)
        {
            double toTop = Math.Min(Math.Abs(r), Math.Abs(r - b.Tf)), toBot = Math.Min(Math.Abs(r - (b.H - b.Tf)), Math.Abs(r - b.H));
            bool inFlange = (r > 0 && r < b.Tf) || (r > b.H - b.Tf && r < b.H);
            yield return D($"Detailing: row at {r:0} mm clears the flange welds", "Fabrication", "distance to flange face ≥ af·√2 + dm/2",
                clear, inFlange ? 0 : Math.Min(toTop, toBot));
        }
        yield return D("Detailing: plate at least as wide as the beam", "Fabrication", "bp ≥ bb", b.B, g.Bp);
        yield return D("Detailing: plate projects past the top flange for its weld", "Fabrication", "projection ≥ af·√2", g.FlangeWeldThroat * Math.Sqrt(2), g.ExtTop);
        yield return D("Detailing: plate projects past the bottom flange for its weld", "Fabrication", "projection ≥ af·√2", g.FlangeWeldThroat * Math.Sqrt(2), g.ExtBottom);
        double tpMax = 0.36 * g.Bolt.D * Math.Sqrt(g.BoltGrade.Fub / g.PlateSteel.Fy(g.Tp));
        yield return new CheckResult("Rotation capacity: end plate thickness (informative)", "EN 1993-1-8 §6.4.2(2)",
            "tp ≤ 0.36·d·√(fub/fy) for rotation capacity", $"tp,max = {tpMax:0.0} mm", g.Tp, double.PositiveInfinity, "mm");
    }

    /// <summary>α of EN 1993-1-8 Figure 6.11 from the usual curve fit: for each α the curve is vertical at λ1,lim = 1.25/(α − 2.75)
    /// above λ2,lim = α·λ1,lim/2, and below it λ1 = λ1,lim + (1 − λ1,lim)·((λ2,lim − λ2)/λ2,lim)^(0.185·α^1.785).
    /// Solved by bisection, 4.45 ≤ α ≤ 8. Check: λ1 = 0.53, λ2 = 0.55 gives 5.4 (chart in the Weynand workshop example: 5.5).</summary>
    public static double Alpha(double lambda1, double lambda2)
    {
        double Curve(double a, double l2)
        {
            double l1lim = 1.25 / (a - 2.75), l2lim = a * l1lim / 2;
            if (l2 >= l2lim) return l1lim;
            return l1lim + (1 - l1lim) * Math.Pow((l2lim - l2) / l2lim, 0.185 * Math.Pow(a, 1.785));
        }
        double lo = 4.45, hi = 8;
        if (lambda1 <= Curve(hi, lambda2)) return hi;
        if (lambda1 >= Curve(lo, lambda2)) return lo;
        for (int i = 0; i < 60; i++)
        {
            double mid = (lo + hi) / 2;
            if (lambda1 > Curve(mid, lambda2)) hi = mid; else lo = mid;
        }
        return lo;
    }

    private static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
}

public sealed record EndPlateDesign(EndPlateMembers Members, EndPlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class EndPlateDesigner
{
    public static EndPlateDesign Verify(EndPlateMembers mem, EndPlateGeometry g, IReadOnlyList<EndPlateForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(x => x.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(x => new ForceSet(x.CaseName, x.Nb, 0, x.Vb, 0, x.Mb, 0)),
            fs => EndPlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new EndPlateDesign(mem, g, EndPlateChecks.Detailing(mem, g).ToList(), outcome);
    }

    private static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>Lightest passing end plate: flush first, then extended (top, or both ends when the moment changes sign).
    /// Bolts 8.8 M16–M30, plates 12–30 mm.</summary>
    public static EndPlateDesign Design(EndPlateMembers mem, IReadOnlyList<EndPlateForces> combos, NationalAnnex na,
        SteelGrade? plateSteel = null)
    {
        plateSteel ??= mem.BeamSteel;
        var b = mem.Beam; var c = mem.Column;
        bool sag = combos.Any(x => x.Mb < 0);
        EndPlateDesign? best = null, fallback = null;
        double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var name in new[] { "M16", "M20", "M24", "M27", "M30" })
        {
            var bolt = BoltSize.Get(name);
            double d0 = bolt.D0, e1 = Up5(1.5 * d0), p = Math.Max(Up5(2.5 * d0), 60);
            foreach (var afw in new[] { Math.Ceiling(0.5 * b.Tf), Math.Ceiling(0.7 * b.Tf) })
            foreach (var aww in new double[] { 4, 5 })
            {
                double w = Up5(Math.Max(2.4 * d0, Math.Max(b.Tw + 2 * aww * Math.Sqrt(2) + bolt.Dm, c.Tw + 2 * c.R + bolt.Dm)));
                double bp = Math.Max(b.B, w + 2 * e1);
                if ((c.B - w) / 2 < 1.2 * d0) continue;
                double x = Up5(afw * Math.Sqrt(2) + bolt.Dm / 2 + 5);     // bolt to flange face
                var layouts = new List<(double Top, double Bot, List<double> Rows)>();
                // flush: two rows under the top flange (or one), one shear row at the bottom
                // flush plates project a little so the outer flange welds fit
                double flush = Math.Max(10, Up5(afw * Math.Sqrt(2) + 2));
                layouts.Add((flush, flush, new List<double> { b.Tf + x, b.H - b.Tf - x }));
                if (b.Tf + x + p < b.H / 2) layouts.Add((flush, flush, new List<double> { b.Tf + x, b.Tf + x + p, b.H - b.Tf - x }));
                // extended at the top (and bottom if sagging occurs)
                double ext = x + e1;
                var extRows = new List<double> { -x, b.Tf + x };
                if (b.Tf + x + p < b.H / 2) extRows.Add(b.Tf + x + p);
                if (sag) { extRows.Add(b.H - b.Tf - x); extRows.Add(b.H + x); layouts.Add((ext, ext, extRows)); }
                else { extRows.Add(b.H - b.Tf - x); layouts.Add((ext, flush, extRows)); }
                foreach (var lay in layouts)
                foreach (var tp in new double[] { 12, 15, 20, 25, 30 })
                {
                    var g = new EndPlateGeometry(tp, bp, lay.Top, lay.Bot, plateSteel, bolt, BoltGrade.G8_8, w, lay.Rows, afw, aww);
                    var d = Verify(mem, g, combos, na);
                    double u = Math.Max(d.Outcome.Critical?.Utilization ?? 0, d.Detailing.Select(q => q.Utilization).DefaultIfEmpty(0).Max());
                    if (u < fallbackU) { fallbackU = u; fallback = d; }
                    if (!d.Passes) continue;
                    double hp = b.H + lay.Top + lay.Bot;
                    double score = hp * bp * tp + lay.Rows.Count * 2 * 8_000 + Array.IndexOf(new[] { "M16", "M20", "M24", "M27", "M30" }, name) * 15_000
                                   + afw * 3_000 + aww * 1_000;
                    if (score < bestScore) { bestScore = score; best = d; }
                    break;
                }
            }
        }
        return best ?? fallback ?? throw new InvalidOperationException(
            $"No bolt size fits the column flange ({c.Name}, b = {c.B:0} mm) with the required edge distances and nut clearances.");
    }
}
