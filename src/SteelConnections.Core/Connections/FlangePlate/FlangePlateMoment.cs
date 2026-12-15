using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.FlangePlate;

/// <summary>
/// Moment-resisting beam-to-beam joint: two secondary beams meet on either side of a primary beam, tops (and bottoms)
/// level. The moment passes over and under the primary through a top and a bottom flange plate, each bolted to the
/// flanges of both secondaries (category A bearing bolts, single shear). The shear goes into the primary web through
/// a header plate on each secondary (checked with the header plate engine, notched secondary). The secondaries are
/// notched to clear the primary flanges; the flange bolts sit on the full section beyond the notch.
///
///   c = distance from the primary web centre line to the first flange bolt row.
/// Top and bottom plates are identical. Units: mm.
/// </summary>
public sealed record FlangePlateGeometry(
    double Tf, double Bf, SteelGrade PlateSteel,
    BoltSize Bolt, BoltGrade BoltGrade, int RowsPerSide, double Pitch, double Gauge, double C, double EndDistance,
    HeaderPlateGeometry Header) : IConnectionGeometry
{
    /// <summary>Plate length over both secondaries.</summary>
    public double Lf => 2 * (C + (RowsPerSide - 1) * Pitch + EndDistance);
    public double E2 => (Bf - Gauge) / 2;
    public int BoltsPerSide => 2 * RowsPerSide;

    public string Describe() =>
        $"Top and bottom flange plates {Lf:0}×{Bf:0}×{Tf:0} {PlateSteel}, {RowsPerSide} rows × 2 {Bolt} {BoltGrade} each side " +
        $"(p = {Pitch:0}, g = {Gauge:0}, first row {C:0} mm from the primary web), shear by header plate: {Header.Describe()}";
}

public sealed record FlangePlateMembers(ISection Primary, SteelGrade PrimarySteel, ISection Secondary, SteelGrade SecondarySteel);

/// <param name="M">Secondary end moment at the primary, hogging (tension at the top) positive. N·mm.</param>
/// <param name="V">Secondary end shear. N.</param>
/// <param name="N">Secondary axial force, tension positive. N.</param>
/// <param name="MOther">End moment of the secondary on the other side (same sign convention).</param>
public sealed record FlangePlateForces(string CaseName, double M, double V, double N = 0, double MOther = 0);

public sealed record FlangePlateDesign(FlangePlateMembers Members, FlangePlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class FlangePlateChecks
{
    static HeaderPlateMembers Hm(FlangePlateMembers m) => new(m.Primary, m.PrimarySteel, m.Secondary, m.SecondarySteel);

    public static IEnumerable<CheckResult> Detailing(FlangePlateMembers mem, FlangePlateGeometry g)
    {
        var pri = mem.Primary; var sec = mem.Secondary; double d0 = g.Bolt.D0;
        yield return D("Detailing: same depth, tops level", "Fabrication (flange plates bridge the primary)",
            "|h1 − h2| ≤ 2 mm", Math.Abs(pri.H - sec.H), 2);
        yield return D("Detailing: plate end distance e1", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, g.EndDistance);
        yield return D("Detailing: plate edge distance e2", "EN 1993-1-8 Table 3.3", "e2 ≥ 1.2·d0", 1.2 * d0, g.E2);
        yield return D("Detailing: flange edge distance", "EN 1993-1-8 Table 3.3", "(b2 − g)/2 ≥ 1.2·d0", 1.2 * d0, (sec.B - g.Gauge) / 2);
        if (g.RowsPerSide > 1) yield return D("Detailing: pitch p", "EN 1993-1-8 Table 3.3", "p ≥ 2.2·d0", 2.2 * d0, g.Pitch);
        yield return D("Detailing: gauge g", "EN 1993-1-8 Table 3.3", "g ≥ 2.4·d0", 2.4 * d0, g.Gauge);
        yield return D("Detailing: nuts clear of the web root", "Fabrication", "g ≥ tw2 + 2r2 + dm", sec.Tw + 2 * sec.R + g.Bolt.Dm, g.Gauge);
        yield return D("Detailing: plate width within the flange", "Fabrication", "bf ≤ b2", g.Bf, sec.B);
        double notchEnd = pri.Tw / 2 + g.Header.Tp + g.Header.NotchLength;
        yield return D("Detailing: first bolt row on the full flange", "EN 1993-1-8 Table 3.3",
            "c − (tw1/2 + tp + notch length) ≥ 1.2·d0", 1.2 * d0, g.C - notchEnd);
        if (g.Header.HasNotchStiffeners)
        {
            double stiffEnd = notchEnd + g.Header.NotchStiffenerExtension;
            yield return D("Detailing: nuts clear of the notch stiffeners", "Fabrication",
                "c ≥ tw1/2 + tp + notch length + stiffener extension + dm/2 + 5", stiffEnd + g.Bolt.Dm / 2 + 5, g.C);
        }
        double maxP = Math.Min(14 * Math.Min(g.Tf, sec.Tf), 200);
        if (g.RowsPerSide > 1) yield return D("Detailing: pitch in compression", "EN 1993-1-8 Table 3.3", "p ≤ min(14·t, 200)", g.Pitch, maxP);
        foreach (var d in HeaderPlateChecks.Detailing(Hm(mem), g.Header)) yield return d with { Name = "Header plate: " + d.Name };
    }

    public static IEnumerable<CheckResult> Run(FlangePlateMembers mem, FlangePlateGeometry g, FlangePlateForces f, NationalAnnex na)
    {
        var sec = mem.Secondary;
        double fyP = g.PlateSteel.Fy(g.Tf), fuP = g.PlateSteel.Fu(g.Tf);
        double fyF = mem.SecondarySteel.Fy(sec.Tf), fuF = mem.SecondarySteel.Fu(sec.Tf);
        double d0 = g.Bolt.D0;
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);
        int n = g.BoltsPerSide;

        // Flange forces: couple between the plate centre lines, axial force shared equally.
        double z = sec.H + g.Tf;
        double mAbs = Math.Max(Math.Abs(f.M), Math.Abs(f.MOther));
        double fT = mAbs / z + Math.Max(0, f.N) / 2;     // tension plate
        double fC = mAbs / z + Math.Max(0, -f.N) / 2;    // compression plate
        double fMax = Math.Max(fT, fC);

        // Bolts, single shear, long joint reduction EN 1993-1-8 §3.8
        double lj = (g.RowsPerSide - 1) * g.Pitch;
        double betaLf = lj > 15 * g.Bolt.D ? Math.Max(0.75, Math.Min(1.0, 1 - (lj - 15 * g.Bolt.D) / (200 * g.Bolt.D))) : 1.0;
        var shear = bolt.Shear(0);
        yield return new CheckResult("Flange bolts in shear", "EN 1993-1-8 Table 3.4, §3.8",
            "F ≤ n · βLf · Fv,Rd", $"{n} · {betaLf:0.###} · {shear.Rd / 1e3:0.0} kN", fMax, n * betaLf * shear.Rd, "N");

        // Bearing: end bolts towards the plate end (plate) and towards the notch (flange) — conservative end-bolt values
        var platePos = new BoltPosition(true, true, g.EndDistance, g.E2, g.Pitch, g.Gauge);
        var flangePos = new BoltPosition(g.RowsPerSide == 1, true, g.RowsPerSide == 1 ? g.EndDistance : 1e6, (sec.B - g.Gauge) / 2,
                                         g.RowsPerSide > 1 ? g.Pitch : 1e6, g.Gauge);
        double fbP = bolt.Bearing(0, g.Tf, fuP, platePos).Rd, fbF = bolt.Bearing(0, sec.Tf, fuF, flangePos).Rd;
        yield return new CheckResult("Bearing on the flange plate", "EN 1993-1-8 Table 3.4", "F ≤ n · Fb,Rd (end bolt values)",
            $"{n} · {fbP / 1e3:0.0} kN", fMax, n * fbP, "N");
        yield return new CheckResult("Bearing on the secondary flange", "EN 1993-1-8 Table 3.4", "F ≤ n · Fb,Rd",
            $"{n} · {fbF / 1e3:0.0} kN", fMax, n * fbF, "N");

        // Plate: gross yield, net section, block tearing (tension plate); buckling over the primary (compression plate)
        double ag = g.Bf * g.Tf, anet = (g.Bf - 2 * d0) * g.Tf;
        yield return new CheckResult("Flange plate, gross section", "EN 1993-1-1 §6.2.3", "Npl,Rd = A · fy / γM0",
            $"{g.Bf:0} · {g.Tf:0} · {fyP:0}", fMax, ag * fyP / na.GammaM0, "N");
        yield return new CheckResult("Flange plate, net section", "EN 1993-1-1 §6.2.3", "Nu,Rd = 0.9 · Anet · fu / γM2",
            $"Anet = {anet:0} mm²", fT, 0.9 * anet * fuP / na.GammaM2, "N");
        double lv = (g.RowsPerSide - 1) * g.Pitch + g.EndDistance;
        double antP = (g.Gauge - d0) * g.Tf, anvP = 2 * (lv - (g.RowsPerSide - 0.5) * d0) * g.Tf;
        double antP2 = 2 * (g.E2 - 0.5 * d0) * g.Tf;
        double btP = Math.Min(fuP * antP / na.GammaM2 + fyP * anvP / (Math.Sqrt(3) * na.GammaM0),
                              fuP * antP2 / na.GammaM2 + fyP * anvP / (Math.Sqrt(3) * na.GammaM0));
        yield return new CheckResult("Flange plate, block tearing", "EN 1993-1-8 §3.10.2 (3.9)",
            "Veff,1,Rd = fu · Ant / γM2 + fy · Anv / (√3 · γM0), inner and outer blocks", $"Anv = {anvP:0} mm²", fT, btP, "N");
        {
            double lcr = 2 * g.C;  // unsupported length over the primary, pinned ends (conservative)
            double i = g.Tf / Math.Sqrt(12);
            double lam = lcr / i / (Math.PI * Math.Sqrt(210000 / fyP));
            double phi = 0.5 * (1 + 0.49 * (lam - 0.2) + lam * lam);
            double chi = lam <= 0.2 ? 1 : Math.Min(1, 1 / (phi + Math.Sqrt(phi * phi - lam * lam)));
            yield return new CheckResult("Flange plate, buckling in compression", "EN 1993-1-1 §6.3.1 (curve c)",
                "Nb,Rd = χ · A · fy / γM1, Lcr = 2c", $"Lcr = {lcr:0} mm, λ̄ = {lam:0.###}, χ = {chi:0.###}", fC, chi * ag * fyP / na.GammaM1, "N");
        }

        // Secondary flange: net section at the first row and block tearing (the flange force enters through the bolts)
        double anetF = (sec.B - 2 * d0) * sec.Tf;
        yield return new CheckResult("Secondary flange, net section", "EN 1993-1-1 §6.2.3", "Nu,Rd = 0.9 · Anet,f · fu / γM2",
            $"Anet = {anetF:0} mm²", fT, 0.9 * anetF * fuF / na.GammaM2, "N");
        double anvF = 2 * (lv - (g.RowsPerSide - 0.5) * d0) * sec.Tf, antF = 2 * ((sec.B - g.Gauge) / 2 - 0.5 * d0) * sec.Tf;
        yield return new CheckResult("Secondary flange, block tearing", "EN 1993-1-8 §3.10.2 (3.9)",
            "Veff,1,Rd = fu · Ant / γM2 + fy · Anv / (√3 · γM0)", $"Ant = {antF:0} mm², Anv = {anvF:0} mm²", fT,
            fuF * antF / na.GammaM2 + fyF * anvF / (Math.Sqrt(3) * na.GammaM0), "N");

        // Secondary beam at the first bolt row: bending with the tension flange holes (EN 1993-1-1 §6.2.5(4))
        double afNet = (sec.B - 2 * d0) * sec.Tf, af = sec.B * sec.Tf;
        bool holesCount = 0.9 * afNet * fuF / na.GammaM2 < af * fyF / na.GammaM0;
        double wpl = sec.WplY - (holesCount ? 2 * d0 * sec.Tf * (sec.H - sec.Tf) : 0);
        yield return new CheckResult("Beam bending at the first bolt row (member check)", "EN 1993-1-1 §6.2.5",
            "M ≤ Wpl,net · fy / γM0", holesCount ? "holes in the tension flange deducted" : "holes not deducted (§6.2.5(4))",
            Math.Abs(f.M), wpl * fyF / na.GammaM0, "N·mm");

        // Unbalanced moment goes into the primary as torsion through the plates: not designed here.
        double dM = Math.Abs(f.M - f.MOther);
        yield return new CheckResult("Unbalanced moment into the primary (member check, informative)", "—",
            "ΔM = |M − M,other| must be resisted by the primary in torsion", $"ΔM = {dM / 1e6:0.00} kNm",
            dM, double.PositiveInfinity, "N·mm");

        // Shear through the header plate
        foreach (var c in HeaderPlateChecks.Run(new HeaderPlateMembers(mem.Primary, mem.PrimarySteel, sec, mem.SecondarySteel),
                     g.Header, new HeaderPlateForces(f.CaseName, Math.Abs(f.V), f.N), na))
            yield return c with { Name = "Header plate: " + c.Name };
    }

    static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
}

public static class FlangePlateDesigner
{
    public static bool IsMemberCheck(CheckResult c) => c.Name.Contains("(member check");

    public static FlangePlateDesign Verify(FlangePlateMembers mem, FlangePlateGeometry g, IReadOnlyList<FlangePlateForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, c.M, 0)),
            fs => FlangePlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new FlangePlateDesign(mem, g, FlangePlateChecks.Detailing(mem, g).ToList(), outcome);
    }

    static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>Lightest passing flange plates (8.8 M16–M24, t 10–30, 1–4 rows per side) with the header plate for the shear.</summary>
    public static FlangePlateDesign Design(FlangePlateMembers mem, IReadOnlyList<FlangePlateForces> combos, NationalAnnex na,
        SteelGrade? plateSteel = null)
    {
        plateSteel ??= SteelGrade.S355;
        var sec = mem.Secondary; var pri = mem.Primary;
        var hm = new HeaderPlateMembers(pri, mem.PrimarySteel, sec, mem.SecondarySteel);
        var header = HeaderPlateDesigner.Design(hm, combos.Select(c => new HeaderPlateForces(c.CaseName, Math.Abs(c.V), c.N)).ToList(), na,
            0, plateSteel).Geometry;
        FlangePlateDesign? best = null, fallback = null;
        double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var name in new[] { "M16", "M20", "M24" })
        {
            var b = BoltSize.Get(name);
            double gauge = Up5(Math.Max(2.4 * b.D0, sec.Tw + 2 * sec.R + b.Dm));
            if ((sec.B - gauge) / 2 < 1.2 * b.D0) continue;
            double e1 = Up5(1.5 * b.D0), p = Math.Max(Up5(2.5 * b.D0), 50);
            double notchEnd = pri.Tw / 2 + header.Tp + header.NotchLength;
            double c = Up5(header.HasNotchStiffeners
                ? Math.Max(notchEnd + e1, notchEnd + header.NotchStiffenerExtension + b.Dm / 2 + 5)
                : notchEnd + e1);
            foreach (var t in new double[] { 10, 12, 15, 20, 25, 30 })
            for (int rows = 1; rows <= 4; rows++)
            {
                var g = new FlangePlateGeometry(t, sec.B, plateSteel, b, BoltGrade.G8_8, rows, p, gauge, c, e1, header);
                var d = Verify(mem, g, combos, na);
                double u = Math.Max(d.Outcome.Governing.Where(x => !IsMemberCheck(x)).Select(x => x.Utilization).DefaultIfEmpty(0).Max(),
                                    d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
                if (u < fallbackU) { fallbackU = u; fallback = d; }
                bool ok = d.Detailing.All(x => x.Passes) && d.Outcome.Governing.Where(x => !IsMemberCheck(x)).All(x => x.Passes);
                if (!ok) continue;
                double score = g.Lf * g.Bf * t * 2 + rows * 2 * 15_000 + Array.IndexOf(new[] { "M16", "M20", "M24" }, name) * 10_000;
                if (score < bestScore) { bestScore = score; best = d; }
                break;
            }
        }
        return best ?? fallback!;
    }
}
