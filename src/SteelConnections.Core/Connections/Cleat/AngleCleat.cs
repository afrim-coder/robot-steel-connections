using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.Cleat;

/// <summary>Equal-leg angle (EN 10056-1). Units mm.</summary>
public sealed record AngleSection(string Name, double Leg, double T, double R)
{
    public static IReadOnlyList<AngleSection> Standard { get; } = new[]
    {
        new AngleSection("L70x70x7", 70, 7, 9), new AngleSection("L80x80x8", 80, 8, 10),
        new AngleSection("L90x90x9", 90, 9, 11), new AngleSection("L100x100x10", 100, 10, 12),
        new AngleSection("L120x120x10", 120, 10, 13), new AngleSection("L120x120x12", 120, 12, 13),
    };
}

/// <summary>
/// Double angle web cleats ("clip angle"), nominally pinned, SCI P358 model: two angles bolted to the web of the
/// supported (secondary) beam in double shear and each bolted to the supporting member (primary beam web or column
/// flange) with one bolt column per angle. The bolt group on the secondary carries the eccentricity (heel to bolt
/// line); the bolts on the support carry shear only.
///
///   Gap = clear distance between the secondary end and the support face. G1 = heel to bolt line on the support leg,
///   G2 = heel to bolt line on the secondary leg. Rows are vertical, one bolt per leg per row. Units mm.
/// </summary>
public sealed record AngleCleatGeometry(
    AngleSection Angle, SteelGrade AngleSteel, BoltSize Bolt, BoltGrade BoltGrade,
    int Rows, double P1, double E1, double CleatTopFromBeamTop, double G1, double G2, double Gap,
    double NotchTop, double NotchBottom, double NotchLength, double SecondaryTopDrop = 0,
    bool SupportIsColumnFlange = false,
    double NotchStiffenerOutstand = 0, double NotchStiffenerThickness = 0,   // horizontal plates along each notch, per side
    double WebDoublerThickness = 0) : IConnectionGeometry                     // plate on one face of the beam web at the cleats
{
    public bool HasNotchStiffeners => NotchStiffenerOutstand > 0 && NotchStiffenerThickness > 0;
    public double Lc => (Rows - 1) * P1 + 2 * E1;
    public string Describe() =>
        $"2 × {Angle.Name} {AngleSteel} × {Lc:0} long, {Rows} rows of {Bolt} {BoltGrade} (p1 = {P1:0}, e1 = {E1:0}), " +
        $"bolt lines {G1:0} mm (support) and {G2:0} mm (beam) from the heel, gap {Gap:0} mm, " +
        $"notches {NotchTop:0} top / {NotchBottom:0} bottom × {NotchLength:0}" + (SecondaryTopDrop > 0 ? $", beam {SecondaryTopDrop:0} mm lower" : "") +
        (HasNotchStiffeners ? $", notch stiffeners 2 × {NotchStiffenerOutstand:0}×{NotchStiffenerThickness:0}" : "") +
        (WebDoublerThickness > 0 ? $", web doubler {WebDoublerThickness:0} mm" : "");
}

public sealed record AngleCleatMembers(ISection Support, SteelGrade SupportSteel, ISection Secondary, SteelGrade SecondarySteel);
public sealed record AngleCleatForces(string CaseName, double V, double N = 0);

public sealed record AngleCleatDesign(AngleCleatMembers Members, AngleCleatGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class AngleCleatChecks
{
    public static IEnumerable<CheckResult> Detailing(AngleCleatMembers mem, AngleCleatGeometry g)
    {
        var sec = mem.Secondary; var sup = mem.Support; var a = g.Angle; double d0 = g.Bolt.D0;
        yield return D("Detailing: cleat end distance e1", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, g.E1);
        yield return D("Detailing: at least 2 bolt rows", "SCI P358 (eccentric bolt group, torsional restraint)", "rows ≥ 2", 2, g.Rows);
        if (g.Rows > 1) yield return D("Detailing: pitch p1", "EN 1993-1-8 Table 3.3", "p1 ≥ 2.2·d0", 2.2 * d0, g.P1);
        yield return D("Detailing: toe distance, support leg", "EN 1993-1-8 Table 3.3", "leg − g1 ≥ 1.2·d0", 1.2 * d0, a.Leg - g.G1);
        yield return D("Detailing: toe distance, beam leg", "EN 1993-1-8 Table 3.3", "leg − g2 ≥ 1.2·d0", 1.2 * d0, a.Leg - g.G2);
        yield return D("Detailing: nut clearance, support leg", "Fabrication", "g1 ≥ t + r + dm/2", a.T + a.R + g.Bolt.Dm / 2, g.G1);
        yield return D("Detailing: nut clearance, beam leg", "Fabrication", "g2 ≥ t + r + dm/2", a.T + a.R + g.Bolt.Dm / 2, g.G2);
        yield return D("Detailing: bolt to beam end", "EN 1993-1-8 Table 3.3", "g2 − gap ≥ 1.2·d0", 1.2 * d0, g.G2 - g.Gap);
        yield return D("Detailing: cleat length for torsional restraint", "SCI P358", "Lc ≥ 0.6 · h2", 0.6 * sec.H, g.Lc);
        yield return D("Detailing: cleat within the beam web", "Fabrication", "cleat top ≥ max(notch, tf2 + r2)",
            Math.Max(g.NotchTop, sec.Tf + sec.R), g.CleatTopFromBeamTop);
        yield return D("Detailing: cleat within the beam web (bottom)", "Fabrication", "cleat bottom ≤ h2 − max(notch, tf2 + r2)",
            g.CleatTopFromBeamTop + g.Lc, sec.H - Math.Max(g.NotchBottom, sec.Tf + sec.R));
        if (!g.SupportIsColumnFlange)
        {
            double top = g.CleatTopFromBeamTop + g.SecondaryTopDrop;
            yield return D("Detailing: cleat clears the support top flange", "Fabrication", "top ≥ tf1 + r1", sup.Tf + sup.R, top);
            yield return D("Detailing: cleat clears the support bottom flange", "Fabrication", "bottom ≤ h1 − tf1 − r1", top + g.Lc, sup.H - sup.Tf - sup.R);
            double needTop = Math.Max(0, sup.Tf + sup.R - g.SecondaryTopDrop);
            if (needTop > 0) yield return D("Detailing: top notch clears the support flange", "Fabrication", "notch ≥ tf1 + r1 − level drop", needTop, g.NotchTop);
            double needBottom = Math.Max(0, g.SecondaryTopDrop + sec.H - (sup.H - sup.Tf - sup.R));
            if (needBottom > 0) yield return D("Detailing: bottom notch clears the support flange", "Fabrication",
                "bottom notch ≥ drop + h2 − (h1 − tf1 − r1)", needBottom, g.NotchBottom);
            if (g.NotchTop > 0 || g.NotchBottom > 0)
                yield return D("Detailing: notch length clears the support flange", "Fabrication", "gap + notch length ≥ (b1 − tw1)/2 + 5",
                    (sup.B - sup.Tw) / 2 + 5, g.Gap + g.NotchLength);
        }
        else
            yield return D("Detailing: bolt cross-centres fit the column flange", "EN 1993-1-8 Table 3.3", "(b1 − (tw2 + 2·g1))/2 ≥ 1.2·d0",
                1.2 * d0, (sup.B - (sec.Tw + 2 * g.G1)) / 2);
        yield return D("Detailing: ductility, cleat thickness", "SCI P358 (ductility)", "t ≤ 0.5·d (8.8 bolts)", a.T, 0.5 * g.Bolt.D);
    }

    public static IEnumerable<CheckResult> Run(AngleCleatMembers mem, AngleCleatGeometry g, AngleCleatForces f, NationalAnnex na)
    {
        var sec = mem.Secondary; var sup = mem.Support; var a = g.Angle;
        double v = Math.Abs(f.V), d0 = g.Bolt.D0, n = g.Rows;
        double fyA = g.AngleSteel.Fy(a.T), fuA = g.AngleSteel.Fu(a.T);
        double fyW = mem.SecondarySteel.Fy(sec.Tw), fuW = mem.SecondarySteel.Fu(sec.Tw);
        double fuS = mem.SupportSteel.Fu(g.SupportIsColumnFlange ? sup.Tf : sup.Tw);
        double fyS = mem.SupportSteel.Fy(g.SupportIsColumnFlange ? sup.Tf : sup.Tw);
        double tS = g.SupportIsColumnFlange ? sup.Tf : sup.Tw;
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);
        double fv = bolt.Shear(0).Rd;

        // ---- Bolts through the beam web: double shear, eccentric group (single vertical line, lever g2)
        double ip = 0; for (int i = 0; i < n; i++) { double z = (i - (n - 1) / 2.0) * g.P1; ip += z * z; }
        double zmax = (n - 1) / 2.0 * g.P1;
        double fVer = v / n, fHor = n > 1 ? v * g.G2 * zmax / ip : 0;
        // a single row cannot resist the moment; SCI requires at least two rows
        double fRes = Math.Sqrt(fVer * fVer + fHor * fHor);
        yield return new CheckResult("Bolts in the beam web, double shear (eccentric group)", "EN 1993-1-8 Table 3.4 (SCI P358)",
            "Fv,Ed = √((V/n)² + (V·g2·zmax/Σz²)²) ≤ 2·Fv,Rd", $"vertical {fVer / 1e3:0.0} kN, horizontal {fHor / 1e3:0.0} kN",
            fRes, 2 * fv, "N");
        // bearing on the beam web and on the two cleat legs, vertical and horizontal, interaction (SCI P358)
        double eBeam = g.G2 - g.Gap, e1Web = g.CleatTopFromBeamTop + g.E1 - g.NotchTop;
        var webVer = new BoltPosition(g.NotchTop > 0, true, Math.Max(e1Web, 1), eBeam, n > 1 ? g.P1 : 1e6, 0);
        var webHor = new BoltPosition(true, g.NotchTop > 0, eBeam, Math.Max(e1Web, 1), 0, n > 1 ? g.P1 : 0);
        var legVer = new BoltPosition(true, true, g.E1, a.Leg - g.G2, n > 1 ? g.P1 : 1e6, 0);
        var legHor = new BoltPosition(true, true, a.Leg - g.G2, g.E1, 0, n > 1 ? g.P1 : 0);
        double tWeb = sec.Tw + g.WebDoublerThickness;   // the bolts pass through the doubler too
        double FbW(BoltPosition p) => bolt.Bearing(0, tWeb, fuW, p).Rd;
        double FbL(BoltPosition p) => 2 * bolt.Bearing(0, a.T, fuA, p).Rd;
        double uWeb = Math.Sqrt(Math.Pow(fVer / FbW(webVer), 2) + Math.Pow(fHor / FbW(webHor), 2));
        double uLeg = Math.Sqrt(Math.Pow(fVer / FbL(legVer), 2) + Math.Pow(fHor / FbL(legHor), 2));
        yield return new CheckResult("Bearing on the beam web", "EN 1993-1-8 Table 3.4 (SCI P358 interaction)",
            "√((Fver/Fb,ver)² + (Fhor/Fb,hor)²) ≤ 1", $"Fb,ver = {FbW(webVer) / 1e3:0.0} kN, Fb,hor = {FbW(webHor) / 1e3:0.0} kN", uWeb, 1, "");
        yield return new CheckResult("Bearing on the cleat legs (beam side)", "EN 1993-1-8 Table 3.4 (SCI P358 interaction)",
            "√((Fver/Fb,ver)² + (Fhor/Fb,hor)²) ≤ 1", $"2 legs: Fb,ver = {FbL(legVer) / 1e3:0.0} kN, Fb,hor = {FbL(legHor) / 1e3:0.0} kN", uLeg, 1, "");

        // ---- Bolts to the support: 2n bolts, single shear, shear only
        var supLeg = new BoltPosition(true, true, g.E1, a.Leg - g.G1, n > 1 ? g.P1 : 1e6, 0);
        var supWeb = new BoltPosition(false, false, 1e6, 1e6, n > 1 ? g.P1 : 1e6, 0);
        double per = v / (2 * n);
        yield return new CheckResult("Bolts to the support, single shear", "EN 1993-1-8 Table 3.4 (SCI P358)",
            "V/(2n) ≤ Fv,Rd", $"{2 * n} bolts", per, fv, "N");
        yield return new CheckResult("Bearing on the cleat legs (support side)", "EN 1993-1-8 Table 3.4",
            "V/(2n) ≤ Fb,Rd (end bolt)", $"t = {a.T:0} mm", per, bolt.Bearing(0, a.T, fuA, supLeg).Rd, "N");
        yield return new CheckResult(g.SupportIsColumnFlange ? "Bearing on the column flange" : "Bearing on the support web", "EN 1993-1-8 Table 3.4",
            "V/(2n) ≤ Fb,Rd (inner bolt, both cleats on one side)", $"t = {tS:0.#} mm", per, bolt.Bearing(0, tS, fuS, supWeb).Rd, "N");

        // ---- Cleats: gross and net shear, block tearing on both legs, bending of the beam leg
        double lc = g.Lc;
        yield return new CheckResult("Cleats, gross shear", "EN 1993-1-1 §6.2.6 (SCI P358, 1.27 for bending)",
            "VRd = 2 · Lc · t · fy / (1.27 · √3 · γM0)", $"2 · {lc:0} · {a.T:0} · {fyA:0}", v, 2 * lc * a.T * fyA / (1.27 * Math.Sqrt(3) * na.GammaM0), "N");
        yield return new CheckResult("Cleats, net shear", "EN 1993-1-1 §6.2.6", "VRd = 2 · (Lc − n·d0) · t · fu / (√3 · γM2)",
            $"Anv = {2 * (lc - n * d0) * a.T:0} mm²", v, 2 * (lc - n * d0) * a.T * fuA / (Math.Sqrt(3) * na.GammaM2), "N");
        foreach (var (leg, gg) in new[] { ("beam", g.G2), ("support", g.G1) })
        {
            double ant = (a.Leg - gg - 0.5 * d0) * a.T, anv = (lc - g.E1 - (n - 0.5) * d0) * a.T;
            yield return new CheckResult($"Cleats, block tearing ({leg} leg)", "EN 1993-1-8 §3.10.2 (3.10), eccentric",
                "Veff,2,Rd = 2 · (0.5 · fu · Ant / γM2 + fy · Anv / (√3 · γM0))", $"Ant = {ant:0} mm², Anv = {anv:0} mm²",
                v, 2 * (0.5 * fuA * ant / na.GammaM2 + fyA * anv / (Math.Sqrt(3) * na.GammaM0)), "N");
        }
        yield return new CheckResult("Cleats, bending of the beam legs", "EN 1993-1-1 §6.2.5 (elastic)",
            "V · g2 ≤ 2 · t · Lc² / 6 · fy / γM0", $"g2 = {g.G2:0} mm", v * g.G2, 2 * a.T * lc * lc / 6 * fyA / na.GammaM0, "N·mm");

        // ---- Beam web at the cleats: shear (net), block tearing when notched at the top
        double hN = sec.H - g.NotchTop - g.NotchBottom;
        double vplN = hN * tWeb * fyW / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("Beam web, gross shear at the connection", "EN 1993-1-1 §6.2.6", "VRd = hN · (tw + td) · fy / (√3 · γM0)",
            $"hN = {hN:0} mm", v, vplN, "N");
        yield return new CheckResult("Beam web, net shear at the bolts", "EN 1993-1-1 §6.2.6", "VRd = (hN − n·d0) · (tw + td) · fu / (√3 · γM2)",
            $"{hN - n * d0:0} · {tWeb:0.#}", v, (hN - n * d0) * tWeb * fuW / (Math.Sqrt(3) * na.GammaM2), "N");
        if (g.NotchTop > 0)
        {
            double ant = (eBeam - 0.5 * d0) * tWeb, anv = (e1Web + (n - 1) * g.P1 - (n - 0.5) * d0) * tWeb;
            yield return new CheckResult("Beam web, block tearing (notched)", "EN 1993-1-8 §3.10.2 (3.10)",
                "Veff,2,Rd = 0.5 · fu · Ant / γM2 + fy · Anv / (√3 · γM0)", $"Ant = {ant:0} mm², Anv = {anv:0} mm²",
                v, 0.5 * fuW * ant / na.GammaM2 + fyW * anv / (Math.Sqrt(3) * na.GammaM0), "N");
        }
        if (g.NotchTop > 0 || g.NotchBottom > 0)
        {
            // Notched section at the end of the notch, elastic, web reduced for high shear (§6.2.8)
            bool topN = g.NotchTop > 0, botN = g.NotchBottom > 0;
            var rects = new List<(double B, double H, double Y)>(); double y = 0;
            double sw = 2 * g.NotchStiffenerOutstand + sec.Tw, ts = g.HasNotchStiffeners ? g.NotchStiffenerThickness : 0;
            if (topN && ts > 0) { rects.Add((sw, ts, y)); y += ts; }
            if (!topN) { rects.Add((sec.B, sec.Tf, y)); y += sec.Tf; }
            double webH = hN - (topN ? ts : sec.Tf) - (botN ? ts : sec.Tf);
            double rho = v > 0.5 * vplN ? Math.Pow(2 * v / vplN - 1, 2) : 0;
            rects.Add((tWeb * (1 - rho), webH, y)); y += webH;
            if (botN && ts > 0) { rects.Add((sw, ts, y)); y += ts; }
            if (!botN) { rects.Add((sec.B, sec.Tf, y)); y += sec.Tf; }
            double area = rects.Sum(r => r.B * r.H), yc = rects.Sum(r => r.B * r.H * (r.Y + r.H / 2)) / area;
            double inertia = rects.Sum(r => r.B * Math.Pow(r.H, 3) / 12 + r.B * r.H * Math.Pow(r.Y + r.H / 2 - yc, 2));
            double w = inertia / Math.Max(yc, y - yc), lever = g.Gap + g.NotchLength;
            yield return new CheckResult("Notched beam, bending at the notch", "EN 1993-1-1 §6.2.5, §6.2.8 (SCI P358)",
                "V · (gap + notch length) ≤ fy · WN / γM0", $"WN = {w / 1e3:0.0}e3 mm³, lever = {lever:0} mm" + (rho > 0 ? $", ρ = {rho:0.###}" : ""),
                v * lever, fyW * w / na.GammaM0, "N·mm");
            if (ts > 0)
            {
                // stiffener flange force into the web over the shorter of notch length and the same length beyond it
                double fSt = v * lever / (hN - ts);
                var wst = new Welds.FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, ts), na);
                double aSt = Math.Max(3, Math.Ceiling(0.5 * Math.Min(sec.Tw, ts)));
                yield return wst.Simplified(fSt / Math.Max(2 * (g.NotchLength - 2 * aSt), 1), aSt) with { Name = $"Notch stiffener welds (a = {aSt:0})" };
            }
            if (g.WebDoublerThickness > 0)
            {
                double k = g.WebDoublerThickness / tWeb, ld = Math.Max(g.NotchLength - 8, 1);
                double fPerMm = Math.Sqrt(Math.Pow(k * v / (2 * ld), 2) + Math.Pow(k * v * lever / (Math.Max(webH, 1) * ld), 2));
                double aD = Math.Max(3, Math.Ceiling(0.5 * Math.Min(sec.Tw, g.WebDoublerThickness)));
                var wd = new Welds.FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, g.WebDoublerThickness), na);
                yield return wd.Simplified(fPerMm, aD) with { Name = $"Web doubler edge welds (a = {aD:0})" };
            }
        }

        // ---- Support: local shear of the web (two planes through the bolt lines), or column flange
        if (!g.SupportIsColumnFlange)
            yield return new CheckResult("Support web, local shear", "EN 1993-1-1 §6.2.6 (SCI P358)",
                "VRd = 2 · Lc · tw1 · fy / (√3 · γM0)", $"2 · {lc:0} · {sup.Tw:0.#}", v, 2 * lc * sup.Tw * fyS / (Math.Sqrt(3) * na.GammaM0), "N");
    }

    private static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
}

public static class AngleCleatDesigner
{
    public static AngleCleatDesign Verify(AngleCleatMembers mem, AngleCleatGeometry g, IReadOnlyList<AngleCleatForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, 0, 0)),
            fs => AngleCleatChecks.Run(mem, g, byName[fs.CaseName], na));
        return new AngleCleatDesign(mem, g, AngleCleatChecks.Detailing(mem, g).ToList(), outcome);
    }

    private static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;
    private static double hNotch(ISection s) => s.H;

    /// <summary>Lightest passing double angle cleat. Angles L70–L120, bolts 8.8 M16–M24, at least 2 rows.
    /// With no combinations only the detailing rules count (starting sizes).</summary>
    public static AngleCleatDesign Design(AngleCleatMembers mem, IReadOnlyList<AngleCleatForces> combos, NationalAnnex na,
        double secondaryTopDrop = 0, bool supportIsColumnFlange = false, SteelGrade? angleSteel = null)
    {
        angleSteel ??= SteelGrade.S355;
        var sup = mem.Support; var sec = mem.Secondary;
        double gap = 10;
        double notchTop = supportIsColumnFlange ? 0 : Math.Max(0, Up5(sup.Tf + sup.R - secondaryTopDrop));
        double notchBottom = supportIsColumnFlange ? 0 : Math.Max(0, Up5(secondaryTopDrop + sec.H - (sup.H - sup.Tf - sup.R)));
        double notchLen = notchTop > 0 || notchBottom > 0 ? Up5((sup.B - sup.Tw) / 2 - gap + 10) : 0;
        AngleCleatDesign? best = null, fallback = null; double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        string[] bolts = { "M16", "M20", "M24" };
        foreach (var name in bolts)
        {
            var b = BoltSize.Get(name);
            double e1 = Up5(1.5 * b.D0), p1 = Math.Max(Up5(2.5 * b.D0), 60);
            double top = Math.Max(notchTop, sec.Tf + sec.R) + 5;
            if (!supportIsColumnFlange) top = Math.Max(top, sup.Tf + sup.R - secondaryTopDrop + 5);
            double bottom = sec.H - Math.Max(notchBottom, sec.Tf + sec.R) - 5;
            if (!supportIsColumnFlange) bottom = Math.Min(bottom, sup.H - sup.Tf - sup.R - secondaryTopDrop - 5);
            int maxRows = Math.Max(2, (int)Math.Floor((bottom - top - 2 * e1) / p1) + 1);
            foreach (var ang in AngleSection.Standard.Where(x => x.T <= 0.5 * b.D))
            {
                double gMin = Up5(ang.T + ang.R + b.Dm / 2);
                double g1 = Math.Max(gMin, ang.Leg - Up5(1.5 * b.D0));   // bolt as far out as the toe distance allows
                double g2 = Math.Max(g1, gap + Up5(1.5 * b.D0));
                if (ang.Leg - g2 < 1.2 * b.D0) continue;
                for (int rows = 2; rows <= maxRows; rows++)
                {
                    double e1r = Math.Max(e1, Up5((0.6 * sec.H - (rows - 1) * p1) / 2));
                    if ((rows - 1) * p1 + 2 * e1r > bottom - top) e1r = e1;
                    bool notched = notchTop > 0 || notchBottom > 0;
                    double outstand = Math.Floor(((sec.B - sec.Tw) / 2 - 10) / 5) * 5;
                    var options = notched
                        ? (from td in new double[] { 0, 6, 8, 10 } from tst in new double[] { 0, 8, 10, 12 } select (tst, td)).ToArray()
                        : new[] { (0.0, 0.0) };
                    bool passed = false;
                    foreach (var (tst, td) in options)
                    {
                        // stiffeners must leave the cleat room: top/bottom of the cleat clear of them
                        double topS = notchTop > 0 && tst > 0 ? Math.Max(top, notchTop + tst + 5) : top;
                        double botS = notchBottom > 0 && tst > 0 ? Math.Min(bottom, sec.H - notchBottom - tst - 5) : bottom;
                        double e1s = (rows - 1) * p1 + 2 * e1r <= botS - topS ? e1r : e1;
                        if ((rows - 1) * p1 + 2 * e1s > botS - topS) continue;
                        var g = new AngleCleatGeometry(ang, angleSteel, b, BoltGrade.G8_8, rows, p1, e1s, topS, g1, g2, gap,
                            notchTop, notchBottom, notchLen, secondaryTopDrop, supportIsColumnFlange, tst > 0 ? outstand : 0, tst, td);
                        var d = Verify(mem, g, combos, na);
                        double u = Math.Max(d.Outcome.Critical?.Utilization ?? 0, d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
                        if (u < fallbackU) { fallbackU = u; fallback = d; }
                        if (!d.Passes) continue;
                        double score = 2 * g.Lc * (2 * ang.Leg - ang.T) * ang.T + rows * 3 * 8_000 + Array.IndexOf(bolts, name) * 10_000
                                       + (tst > 0 ? 40_000 + 2 * outstand * tst * notchLen * 2 : 0) + (td > 0 ? 40_000 + td * hNotch(sec) * notchLen * 2 : 0);
                        if (score < bestScore) { bestScore = score; best = d; }
                        passed = true; break;
                    }
                    if (passed) break;
                }
            }
        }
        return best ?? fallback ?? throw new InvalidOperationException("No angle cleat fits these members.");
    }
}
