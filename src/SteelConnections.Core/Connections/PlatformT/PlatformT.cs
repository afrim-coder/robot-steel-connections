using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;
using SteelConnections.Core.Welds;

namespace SteelConnections.Core.Connections.PlatformT;

/// <summary>
/// "Platform T" (Advance Steel PlatformT): the secondary beam has a partial-depth end plate (as the header plate);
/// a welded T stands off the primary web: its stem is welded to the primary web with two fillet welds, its flange is
/// parallel to the end plate and the two are bolted together. The stand-off lets the secondary clear the primary
/// flanges without (or with a shorter) notch. Nominally pinned.
///
///   Stem: StemLength from the primary web face to the back of the T flange, StemThickness, height = T height.
///   T flange: width = end plate width, thickness TFlange, same height as the end plate.
/// Shear is taken at the bolt plane; the stem and its welds carry V and V·e (e = stem length + T flange thickness).
/// Units mm.
/// </summary>
public sealed record PlatformTGeometry(
    HeaderPlateGeometry EndPlate, double TFlange, double StemThickness, double StemLength, double StemWeldThroat,
    SteelGrade TSteel,
    double FlangeToStemWeldThroat = 0) : IConnectionGeometry   // > 0: T welded from two plates (0 = rolled or cut T section)
{
    public double Height => EndPlate.Hp;
    public double Eccentricity => StemLength + TFlange;
    public string Describe() =>
        $"{EndPlate.Describe()}; welded T: flange {EndPlate.Bp:0}×{TFlange:0}, stem {StemLength:0}×{StemThickness:0}, height {Height:0} {TSteel}, " +
        $"stem welds a = {StemWeldThroat:0} both sides";
}

public sealed record PlatformTMembers(ISection Primary, SteelGrade PrimarySteel, ISection Secondary, SteelGrade SecondarySteel);

public sealed record PlatformTDesign(PlatformTMembers Members, PlatformTGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class PlatformTChecks
{
    /// <summary>The header plate checks see the T flange as the member the end plate is bolted to.</summary>
    static HeaderPlateMembers AsHeader(PlatformTMembers m, PlatformTGeometry g) =>
        new(new ISection("T flange", 100_000, g.EndPlate.Bp, g.TFlange, 0, 0), g.TSteel, m.Secondary, m.SecondarySteel);

    static CheckResult Relabel(CheckResult c) => c with
    {
        Name = c.Name.Replace("primary web, local shear", "T flange, shear").Replace("Primary web, local shear", "T flange, shear")
                     .Replace("primary web", "T flange")
    };

    public static IEnumerable<CheckResult> Detailing(PlatformTMembers mem, PlatformTGeometry g)
    {
        var pri = mem.Primary; var sec = mem.Secondary; var ep = g.EndPlate;
        foreach (var d in HeaderPlateChecks.Detailing(AsHeader(mem, g), ep))
        {
            if (d.Name.Contains("primary")) continue;   // replaced by the T checks below
            yield return Relabel(d);
        }
        double top = ep.PlateTopFromBeamTop + ep.SecondaryTopDrop;
        yield return D("Detailing: T clears the primary top flange", "Fabrication", "T top ≥ tf1 + r1", pri.Tf + pri.R, top);
        yield return D("Detailing: T clears the primary bottom flange", "Fabrication", "T bottom ≤ h1 − tf1 − r1", top + g.Height, pri.H - pri.Tf - pri.R);
        double needTop = Math.Max(0, pri.Tf + pri.R - ep.SecondaryTopDrop);
        double standoff = g.StemLength + g.TFlange + ep.Tp;      // primary web face to the secondary end
        double outstand = (pri.B - pri.Tw) / 2 + 5;
        if (needTop > 0)
        {
            if (standoff < outstand)
                yield return D("Detailing: top notch clears the primary flange", "Fabrication", "notch ≥ tf1 + r1 − level drop (beam end within the flange)", needTop, ep.NotchTop);
            else
                yield return D("Detailing: beam end clears the primary flange tip", "Fabrication", "stem + tT + tp ≥ (b1 − tw1)/2 + 5", outstand, standoff);
            if (ep.NotchTop > 0 && standoff < outstand)
                yield return D("Detailing: notch length clears the primary flange", "Fabrication", "stand-off + notch length ≥ (b1 − tw1)/2 + 5", outstand, standoff - ep.Tp + ep.NotchLength);
        }
        yield return D("Detailing: stem short enough (no lateral-torsional buckling check)", "SCI P358 (short fin plate)",
            "e ≤ tw,T / 0.15", g.Eccentricity, g.StemThickness / 0.15);
        yield return D("Detailing: stem welds fit the stem", "Fabrication", "a ≤ 0.7 · tw,T", g.StemWeldThroat, 0.7 * g.StemThickness + 0.01);
    }

    public static IEnumerable<CheckResult> Run(PlatformTMembers mem, PlatformTGeometry g, HeaderPlateForces f, NationalAnnex na)
    {
        var pri = mem.Primary;
        foreach (var c in HeaderPlateChecks.Run(AsHeader(mem, g), g.EndPlate, f, na)) yield return Relabel(c);

        double v = Math.Abs(f.V), l = g.Height, e = g.Eccentricity, t = g.StemThickness;
        double fyT = g.TSteel.Fy(Math.Max(t, g.TFlange));
        // Stem: shear and bending at the weld root (elastic, shear interaction §6.2.8)
        double vRd = l * t * fyT / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("T stem, shear", "EN 1993-1-1 §6.2.6", "VRd = hT · tw,T · fy / (√3 · γM0)", $"{l:0} · {t:0}", v, vRd, "N");
        double rho = v > 0.5 * vRd ? Math.Pow(2 * v / vRd - 1, 2) : 0;
        yield return new CheckResult("T stem, bending at the primary web", "EN 1993-1-1 §6.2.5, §6.2.8", "V · e ≤ (1 − ρ) · tw,T · hT² / 6 · fy / γM0",
            $"e = {e:0} mm" + (rho > 0 ? $", ρ = {rho:0.###}" : ""), v * e, (1 - rho) * t * l * l / 6 * fyT / na.GammaM0, "N·mm");
        // Stem welds: two lines of length hT, shear V and moment V·e (elastic weld group)
        double lw = l - 2 * g.StemWeldThroat;
        double fv = v / (2 * lw), fm = v * e / (2 * lw * lw / 6);
        var w = new FilletWeld(mem.PrimarySteel, Math.Min(pri.Tw, t), na);
        yield return w.Simplified(Math.Sqrt(fv * fv + fm * fm), g.StemWeldThroat) with { Name = "T stem to primary web welds (V and V·e)" };
        // Primary web: local shear at the stem welds and punching (SCI P358 fin plate rule)
        double fyP = mem.PrimarySteel.Fy(pri.Tw), fuP = mem.PrimarySteel.Fu(pri.Tw);
        if (g.FlangeToStemWeldThroat > 0)
        {
            // Built-up T: the bolt force enters the flange and passes into the stem through two fillet welds over hT
            var wfs = new FilletWeld(g.TSteel, Math.Min(t, g.TFlange), na);
            double lfs = l - 2 * g.FlangeToStemWeldThroat;
            yield return wfs.Simplified(v / (2 * lfs), g.FlangeToStemWeldThroat) with { Name = "T flange to stem welds (built-up T)" };
        }
        yield return new CheckResult("Primary web, local shear at the stem", "EN 1993-1-1 §6.2.6 (SCI P358)", "VRd = hT · tw1 · fy / (√3 · γM0)",
            $"{l:0} · {pri.Tw:0.#}", v, l * pri.Tw * fyP / (Math.Sqrt(3) * na.GammaM0), "N");
        yield return new CheckResult("Primary web, punching (stem thickness)", "SCI P358 (fin plate)", "tw,T ≤ tw1 · fu,1 / (fy,T · γM2)",
            "the web must not tear before the stem yields", t, pri.Tw * fuP / (fyT * na.GammaM2), "mm");
        yield return new CheckResult("Torsion into the primary from V·e (member check, informative)", "—",
            "T = V · (e + tw1/2) must be carried by the primary", $"T = {v * (e + pri.Tw / 2) / 1e6:0.00} kNm", v * (e + pri.Tw / 2), double.PositiveInfinity, "N·mm");
    }

    static CheckResult D(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
}

public static class PlatformTDesigner
{
    public static bool IsMemberCheck(CheckResult c) => c.Name.Contains("(member check");

    public static PlatformTDesign Verify(PlatformTMembers mem, PlatformTGeometry g, IReadOnlyList<HeaderPlateForces> combos, NationalAnnex na)
    {
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, 0, 0)),
            fs => PlatformTChecks.Run(mem, g, byName[fs.CaseName], na));
        return new PlatformTDesign(mem, g, PlatformTChecks.Detailing(mem, g).ToList(), outcome);
    }

    static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>Lightest passing Platform T. The stand-off is chosen so the secondary end clears the primary flange tips
    /// (no notch); the end plate is sized with the header plate designer against a T flange.</summary>
    public static PlatformTDesign Design(PlatformTMembers mem, IReadOnlyList<HeaderPlateForces> combos, NationalAnnex na,
        double secondaryTopDrop = 0, SteelGrade? tSteel = null)
    {
        tSteel ??= SteelGrade.S355;
        var pri = mem.Primary; var sec = mem.Secondary;
        PlatformTDesign? best = null, fallback = null; double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var tf in new double[] { 10, 12, 15 })
        foreach (var tw in new double[] { 10, 12, 15 })
        foreach (var a in new double[] { 5, 6, 8 })
        {
            if (a > 0.7 * tw) continue;
            // a dummy deep "primary" so the end plate designer is not limited by primary flanges; real limits are in Detailing
            var probe = new PlatformTMembers(pri, mem.PrimarySteel, sec, mem.SecondarySteel);
            double outstand = (pri.B - pri.Tw) / 2 + 5;
            var pseudo = new HeaderPlateMembers(new ISection("T flange", Math.Min(pri.H - 2 * (pri.Tf + pri.R), sec.H) + 2 * secondaryTopDrop + 0.0, 1000, tf, 0, 0),
                tSteel, sec, mem.SecondarySteel);
            HeaderPlateDesign hd;
            try { hd = HeaderPlateDesigner.Design(pseudo, combos, na, 0, tSteel); } catch { continue; }
            var ep0 = hd.Geometry;
            double stem = Math.Max(Up5(outstand - tf - ep0.Tp), 30);
            // T must sit between the primary flanges: move the plate down if needed
            double top = Math.Max(ep0.PlateTopFromBeamTop, pri.Tf + pri.R - secondaryTopDrop + 5);
            var ep = ep0 with { PlateTopFromBeamTop = top, SecondaryTopDrop = secondaryTopDrop, NotchTop = 0, NotchBottom = 0, NotchLength = 0,
                                NotchStiffenerOutstand = 0, NotchStiffenerThickness = 0, WebDoublerThickness = 0 };
            var g = new PlatformTGeometry(ep, tf, tw, stem, a, tSteel);
            var d = Verify(probe, g, combos, na);
            double u = Math.Max(d.Outcome.Governing.Where(x => !IsMemberCheck(x)).Select(x => x.Utilization).DefaultIfEmpty(0).Max(),
                                d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
            if (u < fallbackU) { fallbackU = u; fallback = d; }
            if (!(d.Detailing.All(x => x.Passes) && d.Outcome.Governing.Where(x => !IsMemberCheck(x)).All(x => x.Passes))) continue;
            double score = ep.Hp * ep.Bp * (ep.Tp + tf) + ep.Hp * stem * tw + a * 2_000;
            if (score < bestScore) { bestScore = score; best = d; }
        }
        return best ?? fallback ?? throw new InvalidOperationException("No Platform T fits these members.");
    }
}
