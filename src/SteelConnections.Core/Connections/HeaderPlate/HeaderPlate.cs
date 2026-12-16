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

namespace SteelConnections.Core.Connections.HeaderPlate;

/// <summary>
/// Partial-depth (flexible) end plate, also called header plate: a thin plate welded to the web of the
/// supported (secondary) beam and bolted to the web of the supporting (primary) beam with two bolt columns.
/// Nominally pinned, design model of SCI P358 (shear at the face of the primary web; no eccentricity on the bolts),
/// resistances to EN 1993-1-8 / EN 1993-1-1. Positions are measured down from the top of the secondary beam.
/// </summary>
public sealed record HeaderPlateGeometry(
    double Tp, SteelGrade PlateSteel,
    BoltSize Bolt, BoltGrade BoltGrade, int Rows, double P1, double P3,   // P3 = gauge between the two bolt columns
    double PlateTopFromBeamTop, double E1, double Bp,
    double WeldThroat,
    double NotchTop, double NotchBottom, double NotchLength,
    double SecondaryTopDrop = 0,
    double NotchStiffenerOutstand = 0, double NotchStiffenerThickness = 0,
    double WebDoublerThickness = 0,
    double NotchStiffenerExtension = 100,   // stiffener/doubler length beyond the notch end
    double? PrimaryEndDistance = null) : IConnectionGeometry   // corner joint: secondary web centre line to the primary's free end
{
    /// <summary>Horizontal plates welded to the secondary web along each notch (SCI P358 stiffened notch), outstand per side.</summary>
    public bool HasNotchStiffeners => NotchStiffenerOutstand > 0 && NotchStiffenerThickness > 0;
    public double Hp => (Rows - 1) * P1 + 2 * E1;
    public double E2 => (Bp - P3) / 2;

    public string Describe() =>
        $"Header plate {Hp:0}×{Bp:0}×{Tp:0} {PlateSteel}, {Rows} rows × 2 {Bolt} {BoltGrade} (p1 = {P1:0}, p3 = {P3:0}), " +
        $"web welds a = {WeldThroat:0} both sides, notches {NotchTop:0} top / {NotchBottom:0} bottom × {NotchLength:0}" +
        (SecondaryTopDrop > 0 ? $", secondary {SecondaryTopDrop:0} mm lower" : "") +
        (HasNotchStiffeners ? $", notch stiffeners 2 × {NotchStiffenerOutstand:0}×{NotchStiffenerThickness:0} per notch" : "") +
        (WebDoublerThickness > 0 ? $", web doubler {WebDoublerThickness:0} mm" : "") +
        (PrimaryEndDistance is { } pe ? $", primary ends {pe:0} mm past the secondary web (corner)" : "");
    /// <summary>Corner joint: distance from the outer bolt column to the primary's free end.</summary>
    public double? PrimaryEdge => PrimaryEndDistance is { } pe ? pe - P3 / 2 : null;
}

public sealed record HeaderPlateMembers(ISection Primary, SteelGrade PrimarySteel, ISection Secondary, SteelGrade SecondarySteel);

public sealed record HeaderPlateForces(string CaseName, double V, double N = 0, double M = 0);   // M: only used by moment variants (Platform T)

public sealed record HeaderPlateDesign(HeaderPlateMembers Members, HeaderPlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class HeaderPlateChecks
{
    public static IEnumerable<CheckResult> Detailing(HeaderPlateMembers mem, HeaderPlateGeometry g)
    {
        var pri = mem.Primary; var sec = mem.Secondary;
        double d0 = g.Bolt.D0;
        yield return D("Detailing: end distance e1", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, g.E1);
        if (g.PrimaryEdge is double pEdge)
            yield return D("Detailing: bolts to the primary's free end (corner)", "EN 1993-1-8 Table 3.3",
                "e2,primary = end distance − p3/2 ≥ 1.2·d0", 1.2 * d0, pEdge);
        yield return D("Detailing: edge distance e2", "EN 1993-1-8 Table 3.3", "e2 ≥ 1.2·d0", 1.2 * d0, g.E2);
        if (g.Rows > 1) yield return D("Detailing: pitch p1", "EN 1993-1-8 Table 3.3", "p1 ≥ 2.2·d0", 2.2 * d0, g.P1);
        yield return D("Detailing: gauge p3", "EN 1993-1-8 Table 3.3", "p3 ≥ 2.4·d0", 2.4 * d0, g.P3);
        yield return D("Detailing: gauge clears secondary web, doubler and welds", "Fabrication",
            "p3 ≥ tw2 + 2·td + 2·a·√2 + dm", sec.Tw + 2 * g.WebDoublerThickness + 2 * g.WeldThroat * Math.Sqrt(2) + g.Bolt.Dm, g.P3);
        yield return D("Detailing: ductility, plate thickness", "SCI P358 (ductility)", "tp ≤ 0.5·d (8.8 bolts)", g.Tp, 0.5 * g.Bolt.D);
        yield return D("Detailing: plate depth for torsional restraint", "SCI P358 (partial depth end plates)",
            "hp ≥ 0.6 · h2", 0.6 * sec.H, g.Hp);
        double top = g.PlateTopFromBeamTop + g.SecondaryTopDrop;
        yield return D("Detailing: plate clears primary top flange", "Fabrication", "plate top ≥ tf1 + r1", pri.Tf + pri.R, top);
        yield return D("Detailing: plate clears primary bottom flange", "Fabrication", "plate bottom ≤ h1 − tf1 − r1", top + g.Hp, pri.H - pri.Tf - pri.R);
        // The notch stiffeners stop behind the end plate; only the web-to-plate welds (which stop a short of the plate
        // ends) must fit between them.
        double stTop = g.NotchTop > 0 && g.HasNotchStiffeners ? g.NotchTop + g.NotchStiffenerThickness - g.WeldThroat : 0;
        double stBot = g.NotchBottom > 0 && g.HasNotchStiffeners ? g.NotchBottom + g.NotchStiffenerThickness - g.WeldThroat : 0;
        yield return D("Detailing: plate within secondary web", "Fabrication",
            "plate top ≥ max(notch, tf2 + r2); web weld clears stiffener: plate top + a ≥ notch + ts",
            Math.Max(Math.Max(g.NotchTop, stTop), sec.Tf + sec.R), g.PlateTopFromBeamTop);
        if (stBot > 0)
            yield return D("Detailing: web weld clears bottom notch stiffener", "Fabrication",
                "plate bottom − a ≤ h2 − notch − ts", g.PlateTopFromBeamTop + g.Hp, sec.H - stBot);
        yield return D("Detailing: at least 2 bolt rows", "SCI P358 (torsional restraint, robustness)", "rows ≥ 2", 2, g.Rows);
        double needTop = Math.Max(0, pri.Tf + pri.R - g.SecondaryTopDrop);
        if (needTop > 0)
            yield return D("Detailing: top notch clears primary flange", "Fabrication", "top notch ≥ tf1 + r1 − level drop", needTop, g.NotchTop);
        double needBottom = Math.Max(0, g.SecondaryTopDrop + sec.H - (pri.H - pri.Tf - pri.R));
        if (needBottom > 0)
            yield return D("Detailing: bottom notch clears primary flange", "Fabrication",
                "bottom notch ≥ drop + h2 − (h1 − tf1 − r1)", needBottom, g.NotchBottom);
        if (g.NotchTop > 0 || g.NotchBottom > 0)
            yield return D("Detailing: notch length clears primary flange", "Fabrication",
                "notch length ≥ (b1 − tw1)/2 − tp + 10", (pri.B - pri.Tw) / 2 - g.Tp + 10, g.NotchLength);
    }

    public static IEnumerable<CheckResult> Run(HeaderPlateMembers mem, HeaderPlateGeometry g, HeaderPlateForces f, NationalAnnex na)
    {
        var pri = mem.Primary; var sec = mem.Secondary;
        double fyP = g.PlateSteel.Fy(g.Tp), fuP = g.PlateSteel.Fu(g.Tp);
        double fyW = mem.SecondarySteel.Fy(sec.Tw), fuW = mem.SecondarySteel.Fu(sec.Tw);
        double fuPri = mem.PrimarySteel.Fu(pri.Tw);
        double v = Math.Abs(f.V);
        int nb = 2 * g.Rows;
        double d0 = g.Bolt.D0;
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);

        // ---- Bolt group in shear (SCI P358: no eccentricity for a flexible end plate)
        var shear = bolt.Shear(0);
        yield return new CheckResult($"Bolt group shear ({nb} × {g.Bolt} {g.BoltGrade})", "EN 1993-1-8 Table 3.4",
            "VRd = n · Fv,Rd", $"{nb} · {shear.Rd / 1e3:0.0} kN", v, nb * shear.Rd, "N");

        // ---- Bearing: on the end plate and on the primary web (two-sided primary: only one side counted here)
        var platePos = new BoltPosition(true, true, g.E1, g.E2, g.Rows > 1 ? g.P1 : 0, g.P3);
        var fbPlate = bolt.Bearing(0, g.Tp, fuP, platePos).Rd;
        // Primary web: no free edges near the bolts, except at a corner where the primary ends beside the outer bolt column
        var webPos = g.PrimaryEdge is double pe
            ? new BoltPosition(false, true, 1e6, pe, g.Rows > 1 ? g.P1 : 1e6, g.P3)
            : new BoltPosition(false, false, 1e6, 1e6, g.Rows > 1 ? g.P1 : 1e6, g.P3);
        var fbWeb = bolt.Bearing(0, pri.Tw, fuPri, webPos).Rd;
        yield return new CheckResult("Bearing on the end plate", "EN 1993-1-8 Table 3.4",
            "VRd = n · Fb,Rd (end bolt values, conservative)", $"{nb} · {fbPlate / 1e3:0.0} kN", v, nb * fbPlate, "N");
        yield return new CheckResult("Bearing on the primary web", "EN 1993-1-8 Table 3.4",
            g.PrimaryEdge is null ? "VRd = n · Fb,Rd (inner bolts, no free edge)" : "VRd = n · Fb,Rd (edge bolts at the primary's free end)",
            $"{nb} · {fbWeb / 1e3:0.0} kN", v, nb * fbWeb, "N");

        // ---- End plate: gross and net shear (two shear planes, one each side of the bolt columns), block tearing
        double hp = g.Hp;
        yield return new CheckResult("End plate, gross shear", "EN 1993-1-1 §6.2.6 (SCI P358, 1.27 for bending)",
            "VRd,g = 2 · hp · tp · fy / (1.27 · √3 · γM0)", $"2 · {hp:0} · {g.Tp:0} · {fyP:0} / (1.27 · √3 · {na.GammaM0:0.00})",
            v, 2 * hp * g.Tp * fyP / (1.27 * Math.Sqrt(3) * na.GammaM0), "N");
        double anv = 2 * (hp - g.Rows * d0) * g.Tp;
        yield return new CheckResult("End plate, net shear", "EN 1993-1-1 §6.2.6",
            "VRd,n = 2 · (hp − n1·d0) · tp · fu / (√3 · γM2)", $"Anv = {anv:0} mm²", v, anv * fuP / (Math.Sqrt(3) * na.GammaM2), "N");
        double anvBt = 2 * (hp - g.E1 - (g.Rows - 0.5) * d0) * g.Tp;
        double antBt = 2 * (g.E2 - 0.5 * d0) * g.Tp;
        yield return new CheckResult("End plate, block tearing", "EN 1993-1-8 §3.10.2 (3.9)",
            "Veff,1,Rd = fu · Ant / γM2 + fy · Anv / (√3 · γM0)",
            $"Ant = {antBt:0} mm², Anv = {anvBt:0} mm²", v, fuP * antBt / na.GammaM2 + fyP * anvBt / (Math.Sqrt(3) * na.GammaM0), "N");

        // ---- Secondary web at the end plate (only the welded depth hp carries the shear) and its welds
        // A web doubler (if any) runs from the notch to the end plate and is welded to it, so it adds to this shear area.
        double tShear = sec.Tw + g.WebDoublerThickness;
        yield return new CheckResult("Secondary web shear at the end plate", "EN 1993-1-1 §6.2.6 (SCI P358)",
            "VRd = hp · (tw2 + td) · fy / (√3 · γM0)", $"{hp:0} · {tShear:0.#} · {fyW:0} / √3", v, hp * tShear * fyW / (Math.Sqrt(3) * na.GammaM0), "N");
        var weld = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, g.Tp), na);
        // Two weld lines in both cases: with a doubler, the web side under the doubler cannot be welded, so it is
        // the web's far side plus the doubler's outer face.
        double lw = 2 * (hp - 2 * g.WeldThroat);
        yield return Rename(weld.Simplified(Math.Sqrt(v * v + f.N * f.N) / lw, g.WeldThroat), "Secondary web to end plate welds");

        // ---- Notched secondary: shear and bending at the end of the notch (lever = tp + notch length)
        bool topN = g.NotchTop > 0, botN = g.NotchBottom > 0;
        if (topN || botN)
        {
            double hRemain = sec.H - g.NotchTop - g.NotchBottom;
            double tWeb = sec.Tw + g.WebDoublerThickness;
            double av = hRemain * tWeb;
            double vRd = av * fyW / (Math.Sqrt(3) * na.GammaM0);
            yield return new CheckResult("Notched secondary, shear", "EN 1993-1-1 §6.2.6", "VRd = hN · (tw + td) · fy / (√3 · γM0)",
                $"hN = {hRemain:0} mm, tw + td = {tWeb:0.#} mm", v, vRd, "N");
            // Section at the end of the notch, built from rectangles (y measured down from its top), elastic modulus.
            var rects = new List<(double B, double H, double Y)>();
            double y = 0;
            double sw = 2 * g.NotchStiffenerOutstand + sec.Tw;
            if (topN && g.HasNotchStiffeners) { rects.Add((sw, g.NotchStiffenerThickness, y)); y += g.NotchStiffenerThickness; }
            if (!topN) { rects.Add((sec.B, sec.Tf, y)); y += sec.Tf; }
            double webH = hRemain - (topN ? 0 : sec.Tf) - (botN ? 0 : sec.Tf)
                          - (topN && g.HasNotchStiffeners ? g.NotchStiffenerThickness : 0)
                          - (botN && g.HasNotchStiffeners ? g.NotchStiffenerThickness : 0);
            // High shear (V > 0.5·Vpl,Rd): reduce the web thickness by (1 − ρ), EN 1993-1-1 §6.2.8(3)
            double rho = v > 0.5 * vRd ? Math.Pow(2 * v / vRd - 1, 2) : 0;
            rects.Add(((sec.Tw + g.WebDoublerThickness) * (1 - rho), webH, y)); y += webH;
            if (botN && g.HasNotchStiffeners) { rects.Add((sw, g.NotchStiffenerThickness, y)); y += g.NotchStiffenerThickness; }
            if (!botN) { rects.Add((sec.B, sec.Tf, y)); y += sec.Tf; }
            double area = rects.Sum(r => r.B * r.H);
            double yc = rects.Sum(r => r.B * r.H * (r.Y + r.H / 2)) / area;
            double inertia = rects.Sum(r => r.B * Math.Pow(r.H, 3) / 12 + r.B * r.H * Math.Pow(r.Y + r.H / 2 - yc, 2));
            double w = inertia / Math.Max(yc, y - yc);
            string desc = (topN && botN ? "double notch" : "single notch") + (g.HasNotchStiffeners ? ", stiffened" : "") + ", elastic"
                          + (rho > 0 ? $", web reduced for shear (ρ = {rho:0.###})" : "");
            double lever = g.Tp + g.NotchLength;
            yield return new CheckResult("Notched secondary, bending at the notch", "EN 1993-1-1 §6.2.5, §6.2.8 (SCI P358)",
                "V · (tp + notch length) ≤ fy · WN / γM0", $"{desc}: WN = {w / 1e3:0.0}e3 mm³, lever = {lever:0} mm",
                v * lever, fyW * w / na.GammaM0, "N·mm");
            if (g.HasNotchStiffeners)
            {
                // Each notch stiffener carries the flange force of the notch moment. It builds up along the notch and is
                // passed into the full section beyond it, through two fillet welds along the web: the shorter of the two
                // lengths governs.
                double armLever = hRemain - g.NotchStiffenerThickness;
                double fStiff = v * lever / armLever;
                var sw2 = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, g.NotchStiffenerThickness), na);
                double lws = 2 * (Math.Min(g.NotchStiffenerExtension, g.NotchLength) - 2 * g.WeldThroat);
                yield return Rename(sw2.Simplified(fStiff / Math.Max(lws, 1), g.WeldThroat), "Notch stiffener welds");
            }
            if (g.WebDoublerThickness > 0)
            {
                // The doubler takes its share td/(tw + td) of the shear and of the notch moment, and passes it into the
                // web beyond the notch through its top and bottom edge welds (one fillet each, the doubler is on one
                // face). Vertical force per mm: Vd / (2·L); horizontal couple per mm: Md / (hd·L); L = shorter of the
                // notch length and the extension beyond it, less the weld ends.
                double k = g.WebDoublerThickness / (sec.Tw + g.WebDoublerThickness);
                double vd = k * v, md = k * v * lever, hd = Math.Max(webH, 1);
                double ld = Math.Max(Math.Min(g.NotchStiffenerExtension, g.NotchLength) - 2 * g.WeldThroat, 1);
                double fPerMm = Math.Sqrt(Math.Pow(vd / (2 * ld), 2) + Math.Pow(md / (hd * ld), 2));
                var dw = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, g.WebDoublerThickness), na);
                yield return Rename(dw.Simplified(fPerMm, g.WeldThroat), "Web doubler edge welds");
            }
        }

        // ---- Primary web: punching/local shear (SCI P358) — shear on the two vertical planes through the bolt columns
        // At a corner the primary ends beside the outer bolt column, so only the inner plane is counted (conservative).
        int planes = g.PrimaryEdge is null ? 2 : 1;
        double localRd = planes * hp * pri.Tw * mem.PrimarySteel.Fy(pri.Tw) / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("Primary web, local shear", "EN 1993-1-1 §6.2.6 (SCI P358)",
            $"VRd = {planes} · hp · tw1 · fy / (√3 · γM0)" + (planes == 1 ? " (corner: inner plane only)" : ""),
            $"{planes} · {hp:0} · {pri.Tw:0.#}", v, localRd, "N");
    }

    private static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");

    private static CheckResult Rename(CheckResult c, string prefix) => c with { Name = $"{prefix}: {c.Name}" };
}

public static class HeaderPlateDesigner
{
    public static HeaderPlateDesign Verify(HeaderPlateMembers mem, HeaderPlateGeometry g, IReadOnlyList<HeaderPlateForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, 0, 0)),
            fs => HeaderPlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new HeaderPlateDesign(mem, g, HeaderPlateChecks.Detailing(mem, g).ToList(), outcome);
    }

    private static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>Lightest passing header plate for the given level drop (0 = tops level). Bolts 8.8 M16–M24, tp 8–12 (≤ d/2).</summary>
    public static HeaderPlateDesign Design(HeaderPlateMembers mem, IReadOnlyList<HeaderPlateForces> combos, NationalAnnex na,
        double secondaryTopDrop = 0, SteelGrade? plateSteel = null, double? primaryEndDistance = null)
    {
        plateSteel ??= SteelGrade.S355;
        var pri = mem.Primary; var sec = mem.Secondary;
        double notchTop = Math.Max(0, Up5(pri.Tf + pri.R - secondaryTopDrop));
        double notchBottom = Math.Max(0, Up5(secondaryTopDrop + sec.H - (pri.H - pri.Tf - pri.R)));
        string[] bolts = { "M16", "M20", "M24" };
        HeaderPlateDesign? best = null, fallback = null;
        double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var name in bolts)
        {
            var b = BoltSize.Get(name);
            double e1 = Up5(1.25 * b.D0), p1 = Math.Max(Up5(2.5 * b.D0), 50);
            double p3 = Math.Max(Up5(2.4 * b.D0), Up5(sec.Tw + 2 * 6 * Math.Sqrt(2) + b.Dm));
            double e2 = Up5(1.5 * b.D0);
            // plate must sit inside both: secondary web below notch/root and primary clear web
            double top = Math.Max(Math.Max(notchTop, sec.Tf + sec.R), pri.Tf + pri.R - secondaryTopDrop) + 5;
            double bottom = Math.Min(sec.H - Math.Max(notchBottom, sec.Tf + sec.R), pri.H - pri.Tf - pri.R - secondaryTopDrop) - 5;
            int maxRows = Math.Max(1, (int)Math.Floor((bottom - top - 2 * e1) / p1) + 1);
            foreach (var tp in new double[] { 8, 10, 12 }.Where(t => t <= 0.5 * b.D))
            foreach (var a in new double[] { 4, 5, 6 })
            for (int rows = Math.Min(2, maxRows); rows <= maxRows; rows++)
            {
                // Grow the end distance so the plate reaches 0.6·h2 when it fits (SCI torsional restraint)
                double e1r = Math.Max(e1, Up5((0.6 * sec.H - (rows - 1) * p1) / 2));
                if ((rows - 1) * p1 + 2 * e1r > bottom - top) e1r = e1;
                double p3r = Math.Max(p3, Up5(sec.Tw + 2 * 10 + 2 * a * Math.Sqrt(2) + b.Dm));   // room for a doubler up to 10 mm
                double bpr = p3r + 2 * e2;
                double notchLen = (notchTop > 0 || notchBottom > 0) ? Up5((pri.B - pri.Tw) / 2 - tp + 10) : 0;
                bool passed = false;
                bool notched = notchTop > 0 || notchBottom > 0;
                double outstand = Math.Floor(((sec.B - sec.Tw) / 2 - 10) / 5) * 5;
                var options = notched
                    ? (from td in new double[] { 0, 6, 8, 10 } from ts in new double[] { 0, 8, 10, 12, 15 } select (ts, td)).ToArray()
                    : new[] { (0.0, 0.0) };
                foreach (var (ts, td) in options)
                {
                    // Plate must sit between the notch stiffeners with room for its weld
                    double topS = notchTop > 0 && ts > 0 ? Math.Max(top, notchTop + ts - a) : top;
                    double botS = notchBottom > 0 && ts > 0 ? Math.Min(bottom, sec.H - notchBottom - ts + a) : bottom;
                    double e1s = e1r;
                    if ((rows - 1) * p1 + 2 * e1s > botS - topS) e1s = e1;
                    if ((rows - 1) * p1 + 2 * e1s > botS - topS) continue;
                    var g = new HeaderPlateGeometry(tp, plateSteel, b, BoltGrade.G8_8, rows, p1, p3r, topS, e1s, bpr, a,
                        notchTop, notchBottom, notchLen, secondaryTopDrop, ts > 0 ? outstand : 0, ts, td,
                        PrimaryEndDistance: primaryEndDistance);
                    var d = Verify(mem, g, combos, na);
                    double u = Math.Max(d.Outcome.Critical?.Utilization ?? 0, d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
                    if (u < fallbackU) { fallbackU = u; fallback = d; }
                    if (!d.Passes) continue;
                    double score = g.Hp * g.Bp * tp + rows * 16_000 + Array.IndexOf(bolts, name) * 10_000
                                   + (ts > 0 ? 40_000 + 2 * outstand * ts * (notchLen + 100) : 0)
                                   + (td > 0 ? 40_000 + td * (sec.H - notchTop - notchBottom) * (notchLen + 100) : 0);
                    if (score < bestScore) { bestScore = score; best = d; }
                    passed = true;
                    break;
                }
                if (passed) break;
            }
        }
        return best ?? fallback!;
    }
}
