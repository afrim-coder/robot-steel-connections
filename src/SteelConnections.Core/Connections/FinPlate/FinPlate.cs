using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;
using SteelConnections.Core.Welds;

namespace SteelConnections.Core.Connections.FinPlate;

/// <summary>
/// Fin plate (shear tab) welded to the web of a supporting (primary) beam, bolted to the web of the
/// supported (secondary) beam with one vertical line of bolts. The secondary beam is notched top
/// and/or bottom to clear the primary flanges. Nominally pinned; follows EN 1993-1-8 with the
/// detailing and design model of SCI P358 (ductility, eccentricity at the bolt line).
///
/// z  = horizontal distance from the weld (primary web face) to the bolt line.
/// Positions measured downwards from the TOP of the secondary beam.
/// </summary>
public sealed record FinPlateGeometry(
    double Tp, SteelGrade PlateSteel,
    BoltSize Bolt, BoltGrade BoltGrade, int Rows, double P1,
    double FirstBoltFromTop,  // bolt 1 below top of secondary beam
    double E1Plate,           // plate top/bottom edge to the nearest bolt (vertical)
    double Gap,               // secondary beam end to primary web face
    double E2Beam,            // bolt line to secondary beam end (horizontal)
    double E2Plate,           // bolt line to plate free edge (horizontal)
    double WeldThroat,
    double NotchTop, double NotchBottom, double NotchLength,
    bool Extended = false,
    double PrimaryOutstand = 0,
    double SecondaryTopDrop = 0) : IConnectionGeometry  // secondary top below primary top (mm), 0 = level
{
    // Extended fin plate (SCI P358 §5.4 type): plate welded to the primary web AND both primary flanges,
    // projecting past the flange tips so the secondary needs no notches. Then Gap is measured from the
    // primary flange tips and PrimaryOutstand = (b1 − tw1)/2 is added to the lever arm.
    public double Hp => (Rows - 1) * P1 + 2 * E1Plate;
    public double Z => PrimaryOutstand + Gap + E2Beam;
    public double Projection => Gap + E2Beam + E2Plate;     // beyond the primary flange tips (extended) or web (normal)
    public double PlateWidth => PrimaryOutstand + Gap + E2Beam + E2Plate;
    public double PlateTopFromBeamTop => FirstBoltFromTop - E1Plate;

    public string Describe() =>
        $"Fin plate {Hp:0}×{PlateWidth:0}×{Tp:0} {PlateSteel}, {Rows} × {Bolt} {BoltGrade} (p1 = {P1:0}), z = {Z:0}, " +
        (Extended
            ? $"extended (welded to primary web and flanges, projects {Projection:0} mm past the flange tips), weld a = {WeldThroat:0} both sides, no notches"
            : $"weld a = {WeldThroat:0} both sides, notches {NotchTop:0} top / {NotchBottom:0} bottom × {NotchLength:0}");
}

public sealed record FinPlateMembers(ISection Primary, SteelGrade PrimarySteel, ISection Secondary, SteelGrade SecondarySteel);

/// <summary>Secondary beam end forces. V = vertical shear (N), N = tie force (tension +, optional).</summary>
public sealed record FinPlateForces(string CaseName, double V, double N = 0);

public sealed record FinPlateDesign(FinPlateMembers Members, FinPlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class FinPlateChecks
{
    public static IEnumerable<CheckResult> Detailing(FinPlateMembers mem, FinPlateGeometry g)
    {
        var sec = mem.Secondary;
        var pri = mem.Primary;
        double d0 = g.Bolt.D0;
        yield return D("Detailing: plate end distance e1", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, g.E1Plate);
        yield return D("Detailing: plate edge distance e2", "EN 1993-1-8 Table 3.3", "e2 ≥ 1.2·d0", 1.2 * d0, g.E2Plate);
        yield return D("Detailing: beam end distance e2,b", "EN 1993-1-8 Table 3.3", "e2,b ≥ 1.2·d0", 1.2 * d0, g.E2Beam);
        if (g.Rows > 1)
            yield return D("Detailing: bolt pitch p1", "EN 1993-1-8 Table 3.3", "p1 ≥ 2.2·d0", 2.2 * d0, g.P1);
        // Ductility (SCI P358): plate and web yield in bearing before the bolts shear
        yield return D("Detailing: ductility, plate thickness", "SCI P358 (ductility)", "tp ≤ 0.5·d (8.8 bolts)", g.Tp, 0.5 * g.Bolt.D);
        if (g.Extended)
        {
            yield return D("Detailing: secondary clear of primary flange tips", "Fabrication",
                "gap from primary flange tips ≥ 10 mm", 10, g.Gap);
            yield return D("Detailing: plate clears secondary top root", "Fabrication",
                "plate top ≥ tf + r of the secondary", sec.Tf + sec.R, g.PlateTopFromBeamTop);
            yield return D("Detailing: plate clears secondary bottom root", "Fabrication",
                "plate bottom ≤ h − tf − r of the secondary", g.PlateTopFromBeamTop + g.Hp, sec.H - sec.Tf - sec.R);
            yield break;
        }
        // Secondary flanges must clear the primary flanges (notches), given the level difference
        double needTop = Math.Max(0, pri.Tf + pri.R - g.SecondaryTopDrop);
        if (needTop > 0)
            yield return D("Detailing: top notch clears primary flange", "Fabrication",
                "top notch ≥ tf1 + r1 − level drop", needTop, g.NotchTop);
        double needBottom = Math.Max(0, g.SecondaryTopDrop + sec.H - (pri.H - pri.Tf - pri.R));
        if (needBottom > 0)
            yield return D("Detailing: bottom notch clears primary flange", "Fabrication",
                "bottom notch ≥ drop + h2 − (h1 − tf1 − r1)", needBottom, g.NotchBottom);
        // Fit between the primary flanges (plate must clear root radii)
        double clearTop = pri.Tf + pri.R;
        yield return D("Detailing: plate clears primary top flange", "Fabrication",
            "plate top (in primary coordinates) ≥ tf + r of the primary", clearTop, g.PlateTopFromBeamTop + g.SecondaryTopDrop);
        double plateBottom = g.PlateTopFromBeamTop + g.Hp + g.SecondaryTopDrop;
        yield return D("Detailing: plate clears primary bottom flange", "Fabrication",
            "plate bottom ≤ h − tf − r of the primary", plateBottom, pri.H - pri.Tf - pri.R);
        // Bolts must be in the remaining web of the notched secondary
        yield return D("Detailing: top bolt below the top notch", "EN 1993-1-8 Table 3.3",
            "first bolt − top notch ≥ 1.2·d0", 1.2 * d0, g.FirstBoltFromTop - Math.Max(g.NotchTop, sec.Tf));
        double lastBolt = g.FirstBoltFromTop + (g.Rows - 1) * g.P1;
        yield return D("Detailing: bottom bolt above the bottom notch", "EN 1993-1-8 Table 3.3",
            "(h − bottom notch) − last bolt ≥ 1.2·d0", 1.2 * d0, sec.H - Math.Max(g.NotchBottom, sec.Tf) - lastBolt);
        double minNotchLen = (pri.B - pri.Tw) / 2 - g.Gap + 10;
        if (g.NotchTop > 0 || g.NotchBottom > 0)
            yield return D("Detailing: notch length clears primary flange", "Fabrication",
                "notch length ≥ (b1 − tw1)/2 − gap + 10", minNotchLen, g.NotchLength);
    }

    public static IEnumerable<CheckResult> Run(FinPlateMembers mem, FinPlateGeometry g, FinPlateForces f, NationalAnnex na)
    {
        var sec = mem.Secondary;
        var pri = mem.Primary;
        double fyP = g.PlateSteel.Fy(g.Tp), fuP = g.PlateSteel.Fu(g.Tp);
        double fyW = mem.SecondarySteel.Fy(sec.Tw), fuW = mem.SecondarySteel.Fu(sec.Tw);
        double fyPri = mem.PrimarySteel.Fy(pri.Tw);
        double v = Math.Abs(f.V);
        double nT = Math.Max(0, f.N);
        int n = g.Rows;
        double d0 = g.Bolt.D0;
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);

        // ---- Bolt group: shear V at eccentricity z plus tie N; single vertical line (polar moment Σy²)
        double sumY2 = 0;
        for (int i = 0; i < n; i++) { double y = (i - (n - 1) / 2.0) * g.P1; sumY2 += y * y; }
        double yMax = (n - 1) / 2.0 * g.P1;
        double fv = v / n;
        double fhMoment = sumY2 > 0 ? v * g.Z * yMax / sumY2 : 0;
        double fh = fhMoment + nT / n;
        double fBolt = Math.Sqrt(fv * fv + fh * fh);
        yield return Rename(bolt.Shear(fBolt), "Bolt group (V·z + N)");

        // ---- Bearing, vertical and horizontal components separately (Table 3.4 with per-direction e and p)
        CheckResult Bear(string who, double t, double fu, double eVert, double eHor, double pVert, double fComp, bool vertical)
        {
            var pos = vertical
                ? new BoltPosition(true, true, eVert, eHor, n > 1 ? pVert : 0, 0)
                : new BoltPosition(true, true, eHor, eVert, 0, n > 1 ? pVert : 0);
            return Rename(bolt.Bearing(fComp, t, fu, pos), $"Bearing, {who} ({(vertical ? "vertical" : "horizontal")})");
        }
        double eVertWeb = Math.Min(g.FirstBoltFromTop - Math.Max(g.NotchTop, 0), sec.H - Math.Max(g.NotchBottom, 0) - (g.FirstBoltFromTop + (n - 1) * g.P1));
        yield return Bear("fin plate", g.Tp, fuP, g.E1Plate, g.E2Plate, g.P1, fv, true);
        yield return Bear("fin plate", g.Tp, fuP, g.E1Plate, g.E2Plate, g.P1, fh, false);
        yield return Bear("secondary web", sec.Tw, fuW, eVertWeb, g.E2Beam, g.P1, fv, true);
        yield return Bear("secondary web", sec.Tw, fuW, eVertWeb, g.E2Beam, g.P1, fh, false);

        // ---- Fin plate: shear (gross with SCI 1.27 factor for bending interaction, net), block tearing, bending
        double hp = g.Hp;
        double vplGross = hp * g.Tp * fyP / (1.27 * Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("Fin plate, gross shear", "EN 1993-1-1 §6.2.6 (SCI P358, 1.27 for bending)",
            "VRd,g = hp · tp · fy / (1.27 · √3 · γM0)", $"{hp:0} · {g.Tp:0} · {fyP:0} / (1.27 · √3 · {na.GammaM0:0.00})", v, vplGross, "N");
        double anv = (hp - n * d0) * g.Tp;
        double vnet = anv * fuP / (Math.Sqrt(3) * na.GammaM2);
        yield return new CheckResult("Fin plate, net shear", "EN 1993-1-1 §6.2.6, EN 1993-1-8 §3.10",
            "VRd,n = Anv · fu / (√3 · γM2)", $"({hp:0} − {n}·{d0:0}) · {g.Tp:0} · {fuP:0} / (√3 · {na.GammaM2:0.00})", v, vnet, "N");
        // Block tearing (eccentric, two-part: shear along the bolt line from the bottom, tension across to the free edge)
        double anvBt = (hp - g.E1Plate - (n - 0.5) * d0) * g.Tp;
        double antBt = (g.E2Plate - 0.5 * d0) * g.Tp;
        double veff = 0.5 * fuP * antBt / na.GammaM2 + fyP * anvBt / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("Fin plate, block tearing", "EN 1993-1-8 §3.10.2 (3.10)",
            "Veff,2,Rd = 0.5 · fu · Ant / γM2 + fy · Anv / (√3 · γM0)",
            $"Ant = {antBt:0} mm², Anv = {anvBt:0} mm²", v, veff, "N");
        // Bending of the fin plate (SCI: if hp ≥ 2.73·z the plate is not critical in bending).
        // Extended plates: critical section at the primary flange tips, lever = Gap + E2Beam.
        double zBend = g.Extended ? g.Gap + g.E2Beam : g.Z;
        double welP = g.Tp * hp * hp / 6;
        double mRd = fyP * welP / na.GammaM0;
        yield return new CheckResult("Fin plate, bending", "EN 1993-1-1 §6.2.5 (SCI P358)",
            hp >= 2.73 * zBend ? "hp ≥ 2.73·z: bending not critical; V · z ≤ fy · Wel / γM0 shown for information" : "V · z ≤ fy · Wel / γM0",
            $"Wel = {g.Tp:0} · {hp:0}² / 6 = {welP / 1e3:0.0}e3 mm³, z = {zBend:0} mm{(g.Extended ? " (at the primary flange tips)" : "")}",
            v * zBend, mRd, "N·mm");
        // Lateral torsional buckling of long fin plates (SCI P358: needed if z > tp/0.15)
        if (zBend > g.Tp / 0.15)
        {
            double lambdaLT = 2.8 * Math.Sqrt(zBend * hp / (1.5 * g.Tp * g.Tp)) / (86.8 * Math.Sqrt(235 / fyP));
            double phi = 0.5 * (1 + 0.34 * (lambdaLT - 0.2) + lambdaLT * lambdaLT);
            double chi = Math.Min(1, 1 / (phi + Math.Sqrt(phi * phi - lambdaLT * lambdaLT)));
            yield return new CheckResult("Fin plate, lateral torsional buckling", "SCI P358 (long fin plate)",
                "V · z ≤ χLT · fy · Wel / γM1", $"λ̄LT = {lambdaLT:0.###}, χLT = {chi:0.###}", v * zBend, chi * fyP * welP / na.GammaM1, "N·mm");
        }

        // ---- Secondary beam at the connection
        double hRemain = sec.H - g.NotchTop - g.NotchBottom;
        bool notched = g.NotchTop > 0 || g.NotchBottom > 0;
        double avWeb = notched ? hRemain * sec.Tw : sec.AvZ;
        yield return new CheckResult("Secondary web, gross shear", "EN 1993-1-1 §6.2.6",
            "VRd = Av · fy / (√3 · γM0)", $"Av = {avWeb:0} mm²{(notched ? " (notched web)" : "")}", v, avWeb * fyW / (Math.Sqrt(3) * na.GammaM0), "N");
        double anvW = (hRemain - n * d0) * sec.Tw;
        yield return new CheckResult("Secondary web, net shear", "EN 1993-1-1 §6.2.6",
            "VRd,n = Anv · fu / (√3 · γM2)", $"Anv = {anvW:0} mm²", v, anvW * fuW / (Math.Sqrt(3) * na.GammaM2), "N");
        double anvBtW = (g.FirstBoltFromTop + (n - 1) * g.P1 - g.NotchTop - (n - 0.5) * d0) * sec.Tw;
        double antBtW = (g.E2Beam - 0.5 * d0) * sec.Tw;
        yield return new CheckResult("Secondary web, block tearing", "EN 1993-1-8 §3.10.2 (3.10)",
            "Veff,2,Rd = 0.5 · fu · Ant / γM2 + fy · Anv / (√3 · γM0)",
            $"Ant = {antBtW:0} mm², Anv = {anvBtW:0} mm²", v, 0.5 * fuW * antBtW / na.GammaM2 + fyW * anvBtW / (Math.Sqrt(3) * na.GammaM0), "N");
        if (notched)
        {
            // Bending of the notched section at the end of the notch: lever = gap + notch length
            double lever = g.Gap + g.NotchLength;
            double welN = sec.Tw * hRemain * hRemain / 6;   // web-only rectangle (conservative for a double notch)
            bool lowShear = v <= 0.5 * avWeb * fyW / (Math.Sqrt(3) * na.GammaM0);
            double wN = lowShear ? sec.Tw * hRemain * hRemain / 4 : welN;
            yield return new CheckResult("Secondary beam, bending at the notch", "EN 1993-1-1 §6.2.5 (SCI P358)",
                lowShear ? "V · (gap + notch length) ≤ fy · Wpl,N / γM0 (low shear)" : "V · (gap + notch length) ≤ fy · Wel,N / γM0 (high shear)",
                $"hN = {hRemain:0} mm, W = {wN / 1e3:0.0}e3 mm³, lever = {lever:0} mm", v * lever, fyW * wN / na.GammaM0, "N·mm");
        }

        // ---- Welds, fin plate to primary web: two fillet welds length hp, V and moment V·z... (SCI: full strength preferred)
        var weld = new FilletWeld(g.PlateSteel, Math.Min(g.Tp, pri.Tw), na);
        if (g.Extended)
        {
            double hWeb = pri.H - 2 * pri.Tf - 2 * pri.R;
            double fWeb = Math.Sqrt(Math.Pow(v / (2 * hWeb), 2) + Math.Pow(nT / (2 * hWeb), 2));
            yield return Rename(weld.Simplified(fWeb, g.WeldThroat), "Extended plate to primary web welds (V, N)");
            double couple = v * g.Z / (pri.H - pri.Tf);
            double lFlange = 2 * (g.PrimaryOutstand - pri.R);
            yield return Rename(weld.Simplified(couple / Math.Max(lFlange, 1), g.WeldThroat), "Extended plate to primary flange welds (V·z couple)");
            // The primary takes torsion V·z unless restrained (slab, beams on the other side): reported, not checked here.
            yield return new CheckResult("Primary beam torsion from one-sided load (member check)", "EN 1993-1-1 §6.2.7",
                "TEd = V · z — must be resisted by the primary or its restraints",
                $"TEd = {v / 1e3:0.0} kN · {g.Z:0} mm", v * g.Z, double.PositiveInfinity, "N·mm");
        }
        else
        {
        double fwV = v / (2 * hp);
        double fwM = 6 * v * g.Z / (2 * hp * hp);
        double fwN = nT / (2 * hp);
        double fw = Math.Sqrt(fwV * fwV + (fwM + fwN) * (fwM + fwN));
        yield return Rename(weld.Simplified(fw, g.WeldThroat), "Fin plate to primary web welds");

        }

        // ---- Primary beam web: local shear at the fin plate (one side)
        double hLocal = g.Extended ? pri.H - 2 * pri.Tf : hp;
        double localRd = hLocal * pri.Tw * fyPri / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("Primary web, local shear", "EN 1993-1-1 §6.2.6 (SCI P358)",
            "V/2 ≤ hp · tw1 · fy / (√3 · γM0)", $"{hLocal:0} · {pri.Tw:0.#} · {fyPri:0} / (√3 · {na.GammaM0:0.00})", v / 2, localRd, "N");
        // Punching shear of the primary web (SCI P358): tp ≤ tw1 · fu1 / (fyp · γM2/γM0)
        double tpMax = pri.Tw * mem.PrimarySteel.Fu(pri.Tw) / (fyP * na.GammaM2 / na.GammaM0);
        yield return new CheckResult("Primary web, punching", "SCI P358",
            "tp ≤ tw1 · fu1 / (fy,p · γM2 / γM0)", $"tp,max = {tpMax:0.#} mm", g.Tp, tpMax, "mm");
    }

    private static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");

    private static CheckResult Rename(CheckResult c, string prefix) => c with { Name = $"{prefix}: {c.Name}" };
}

public static class FinPlateDesigner
{
    public static FinPlateDesign Verify(FinPlateMembers mem, FinPlateGeometry g, IReadOnlyList<FinPlateForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, 0, 0)),
            fs => FinPlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new FinPlateDesign(mem, g, FinPlateChecks.Detailing(mem, g).ToList(), outcome);
    }

    private static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>
    /// Proposes a fin plate assuming both beams have the same top level. Tries a normal fin plate with notched
    /// secondary first; if none passes, an extended fin plate (welded to the primary web and flanges, no notches).
    /// Bolts 8.8 M16–M24, plate S235/S275/S355 with tp ≤ d/2 (ductility), welds a ≥ 0.5·tp.
    /// </summary>
    public static FinPlateDesign Design(FinPlateMembers mem, IReadOnlyList<FinPlateForces> combos, NationalAnnex na,
        SteelGrade? plateSteel = null, double gap = 10)
    {
        var pri = mem.Primary; var sec = mem.Secondary;
        var steels = plateSteel is null ? new[] { SteelGrade.S355, SteelGrade.S275, SteelGrade.S235 } : new[] { plateSteel };
        string[] bolts = { "M16", "M20", "M24" };
        FinPlateDesign? best = null, fallback = null;
        double bestScore = double.MaxValue, fallbackU = double.MaxValue;

        void Consider(FinPlateGeometry g, double penalty)
        {
            var d = Verify(mem, g, combos, na);
            double u = Math.Max(d.Outcome.Critical?.Utilization ?? 0, d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
            if (u < fallbackU) { fallbackU = u; fallback = d; }
            if (!d.Passes) return;
            double score = g.Hp * g.PlateWidth * g.Tp + g.Rows * 8_000 + Array.IndexOf(bolts, g.Bolt.Name) * 10_000 + penalty;
            if (score < bestScore) { bestScore = score; best = d; }
        }

        foreach (bool extended in new[] { false, true })
        {
            if (extended && best is not null) break;   // prefer the simpler normal fin plate when it works
            double notchTop = extended ? 0 : Up5(pri.Tf + pri.R);
            double notchBottom = extended ? 0 : sec.H > pri.H - pri.Tf - pri.R - 1 ? Up5(sec.H - (pri.H - pri.Tf - pri.R)) : 0;
            double notchLen = extended ? 0 : Up5((pri.B - pri.Tw) / 2 - gap + 10);
            double outstand = extended ? (pri.B - pri.Tw) / 2 : 0;
            foreach (var name in bolts)
            {
                var b = BoltSize.Get(name);
                double e1 = Up5(1.25 * b.D0), e2 = Up5(1.5 * b.D0), p1 = Math.Max(Up5(2.5 * b.D0), 50);
                double top, bottomLimit;
                if (extended)
                {
                    top = sec.Tf + sec.R + e1;
                    bottomLimit = sec.H - sec.Tf - sec.R - e1;
                }
                else
                {
                    top = Math.Max(notchTop, pri.Tf + pri.R) + e1;
                    bottomLimit = Math.Min(sec.H - Math.Max(notchBottom, sec.Tf), pri.H - pri.Tf - pri.R) - e1;
                }
                int maxRows = Math.Max(1, (int)Math.Floor((bottomLimit - top) / p1) + 1);
                foreach (var steel in steels)
                foreach (var tp in new double[] { 6, 8, 10, 12, 15 }.Where(t => t <= 0.5 * b.D))
                for (int rows = 2; rows <= maxRows; rows++)
                {
                    double a = Math.Max(4, Math.Ceiling(0.5 * tp));
                    var g = new FinPlateGeometry(tp, steel, b, BoltGrade.G8_8, rows, p1, top, e1, gap, e2, e2, a,
                        notchTop, notchBottom, notchLen, extended, outstand);
                    Consider(g, extended ? 50_000 : 0);
                }
            }
        }
        return best ?? fallback!;
    }
}
