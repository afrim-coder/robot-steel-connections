using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Components;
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
    double FlangeToStemWeldThroat = 0,   // > 0: T welded from two plates (0 = rolled or cut T section)
    double? StemHeight = null,
    bool StemWeldedToFlanges = false,      // stem fills the clear depth (corners coped) and is welded to both primary flanges
    double StemCope = 0,
    double? TFlangeHeight = null,           // T flange is a separate plate: own height (null = end plate height)
    double? TFlangeWidth = null,            // own width (null = end plate width)
    double? TFlangeTopFromPlateTop = null,  // T flange top below the end plate top (null = centred on the end plate)
    double SecondaryFlangeWeldThroat = 0,
    double TFlangeWeldThroat = 0,
    bool MomentConnection = false) : IConnectionGeometry   // true: the beam-end moment from Robot is designed for (bolts in tension, flange welds, stem)   // > 0: end plate also welded to both flanges of the connected beam   // corner cut of the stem at the primary web/flange root, both legs   // stem height at the primary web, centred on the plate (copes clear the flanges); null = plate height
{
    /// <summary>End plate and T flange height. May be the full beam depth (plate welded to the flanges too).</summary>
    public double Height => EndPlate.Hp;
    /// <summary>T flange (separate plate bolted to the end plate).</summary>
    public double TH => TFlangeHeight ?? EndPlate.Hp;
    public double TB => TFlangeWidth ?? EndPlate.Bp;
    public double TTopFromPlateTop => TFlangeTopFromPlateTop ?? (EndPlate.Hp - TH) / 2;
    /// <summary>End distance of the top/bottom bolt row in the T flange, and edge distance across.</summary>
    public double TE1Top => EndPlate.E1 - TTopFromPlateTop;
    public double TE1Bottom => TTopFromPlateTop + TH - (EndPlate.E1 + (EndPlate.Rows - 1) * EndPlate.P1);
    public double TE2 => (TB - EndPlate.P3) / 2;
    public bool EndPlateWeldedToSecondaryFlanges => SecondaryFlangeWeldThroat > 0;
    /// <summary>T flange welded to both main-beam flanges at their tips (its back face touches the tips).</summary>
    public bool TFlangeWeldedToPrimaryFlanges => TFlangeWeldThroat > 0;

    /// <summary>Where a plate-to-flange fillet weld sits, from s = distance from the beam's outer face to the plate edge:
    /// flush plate (s ≤ 0.5) → weld on the inside of the flange; plate edge inside the flange thickness with room for the leg
    /// (a·√2 ≤ s ≤ tf − 3) → fillet on the outside, in the step; otherwise the weld does not fit.</summary>
    public static FlangeWeldSide SideFor(double s, double a, double tf) =>
        s <= 0.5 ? FlangeWeldSide.Inside : (s >= a * Math.Sqrt(2) - 0.01 && s <= tf - 3 + 0.01 ? FlangeWeldSide.Outside : FlangeWeldSide.DoesNotFit);
    public double EndPlateStepTop => EndPlate.PlateTopFromBeamTop;
    public double EndPlateStepBottom(ISection secondary) => secondary.H - (EndPlate.PlateTopFromBeamTop + EndPlate.Hp);
    public double TFlangeTopInPrimary => EndPlate.PlateTopFromBeamTop + EndPlate.SecondaryTopDrop + TTopFromPlateTop;
    public double TFlangeStepBottom(ISection primary) => primary.H - (TFlangeTopInPrimary + TH);
    public FlangeWeldSide EndPlateWeldSideTop(ISection secondary) => SideFor(EndPlateStepTop, SecondaryFlangeWeldThroat, secondary.Tf);
    public FlangeWeldSide EndPlateWeldSideBottom(ISection secondary) => SideFor(EndPlateStepBottom(secondary), SecondaryFlangeWeldThroat, secondary.Tf);
    public FlangeWeldSide TFlangeWeldSideTop(ISection primary) => SideFor(TFlangeTopInPrimary, TFlangeWeldThroat, primary.Tf);
    public FlangeWeldSide TFlangeWeldSideBottom(ISection primary) => SideFor(TFlangeStepBottom(primary), TFlangeWeldThroat, primary.Tf);
    public double StemH => StemHeight ?? TH;
    /// <summary>Stem top below the end plate top for a free stem (centred on the T flange). A stem welded to the flanges sits at tf1
    /// in main-beam coordinates instead: use <see cref="StemTopInPrimary"/>.</summary>
    public double StemTopFromPlateTop => TTopFromPlateTop + (TH - StemH) / 2;
    /// <summary>Stem top measured from the top of the main beam.</summary>
    public double StemTopInPrimary(ISection primary) =>
        StemWeldedToFlanges ? primary.Tf : EndPlate.PlateTopFromBeamTop + EndPlate.SecondaryTopDrop + StemTopFromPlateTop;
    /// <summary>Length of stem in contact with the main-beam web (between the copes when welded to the flanges).</summary>
    public double StemWebLength => StemWeldedToFlanges ? StemH - 2 * StemCope : StemH;
    /// <summary>Length of each stem-to-flange weld: up to the flange tip, less the cope and the weld end returns.</summary>
    public double StemFlangeWeldLength(ISection primary) =>
        Math.Max(Math.Min(StemLength, (primary.B - primary.Tw) / 2) - StemCope - 2 * StemWeldThroat, 0);
    public double Eccentricity => StemLength + TFlange;
    /// <summary>Moment connection: Robot's My (signed, positive when it adds to |V|·a) is at the main-beam centre line; the bolt
    /// plane is a = tw1/2 + stem + tT further out, so the bolts see max(|M|, |M + |V|·a|).</summary>
    public double BoltMoment(ISection primary, double m, double v) =>
        Math.Max(Math.Abs(m), Math.Abs(m + Math.Abs(v) * (primary.Tw / 2 + StemLength + TFlange)));
    public string Describe() =>
        $"{EndPlate.Describe()}" + (EndPlateWeldedToSecondaryFlanges ? $", end plate also welded to both beam flanges a = {SecondaryFlangeWeldThroat:0}" : "") +
        $"; welded T: flange {TH:0}×{TB:0}×{TFlange:0} (separate plate, top {TTopFromPlateTop:0} mm below the end plate top), stem {StemLength:0}×{StemThickness:0}, stem height at the web {StemH:0} {TSteel}, " +
        $"stem welds a = {StemWeldThroat:0} both sides" + (StemWeldedToFlanges ? ", stem also welded to both primary flanges" : "");
}

public enum FlangeWeldSide { Inside, Outside, DoesNotFit }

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
        new(new ISection("T flange", 100_000, g.TB, g.TFlange, 0, 0), g.TSteel, m.Secondary, m.SecondarySteel);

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
            if (d.Name.StartsWith("Detailing: plate within secondary web")) continue;   // a full-depth plate is allowed here
            yield return Relabel(d);
        }
        double needPlateTop = Math.Max(0, ep.NotchTop);
        if (needPlateTop > 0)
            yield return D("Detailing: end plate within the beam depth (top)", "Fabrication", "plate top ≥ notch", needPlateTop, ep.PlateTopFromBeamTop);
        else if (ep.PlateTopFromBeamTop < 0)
            yield return new CheckResult("Detailing: end plate within the beam depth (top)", "Fabrication", "plate top ≥ 0 (not above the beam)",
                $"plate top {ep.PlateTopFromBeamTop:0.#} mm above the beam", 1, 0, "mm");
        yield return D("Detailing: end plate within the beam depth (bottom)", "Fabrication", "plate bottom ≤ h2 − notch",
            ep.PlateTopFromBeamTop + g.Height, sec.H - ep.NotchBottom);
        double top = ep.PlateTopFromBeamTop + ep.SecondaryTopDrop;            // plate top in primary coordinates
        double stemTop = g.StemTopInPrimary(pri), stemBot = stemTop + g.StemH;
        if (g.StemWeldedToFlanges)
        {
            yield return D("Detailing: stem sits on the primary top flange", "Fabrication", "stem top ≥ tf1", pri.Tf - 0.5, stemTop);
            yield return D("Detailing: stem sits on the primary bottom flange", "Fabrication", "stem bottom ≤ h1 − tf1", stemBot, pri.H - pri.Tf + 0.5);
        }
        else
        {
            yield return D("Detailing: stem clears the primary top flange", "Fabrication", "stem top ≥ tf1 + r1", pri.Tf + pri.R, stemTop);
            yield return D("Detailing: stem clears the primary bottom flange", "Fabrication", "stem bottom ≤ h1 − tf1 − r1", stemBot, pri.H - pri.Tf - pri.R);
        }
        if (!g.StemWeldedToFlanges)   // a stem welded to the flanges may taper down to a shorter plate beyond the flange tips
            yield return D("Detailing: stem not taller than the T flange", "Fabrication", "stem height ≤ T flange height", g.StemH, g.TH);
        double tTop = top + g.TTopFromPlateTop;                               // T flange top in primary coordinates
        bool InFlangeZone(double t, double h) => t < pri.Tf + pri.R || t + h > pri.H - pri.Tf - pri.R;
        bool tInZone = InFlangeZone(tTop, g.TH), epInZone = InFlangeZone(top, g.Height);
        // T flange is a separate plate: it must hold the bolts with its own end and edge distances
        double d0 = ep.Bolt.D0;
        yield return D("Detailing: T flange end distance (top bolt row)", "EN 1993-1-8 Table 3.3", "e1,T ≥ 1.2 · d0", 1.2 * d0, g.TE1Top);
        yield return D("Detailing: T flange end distance (bottom bolt row)", "EN 1993-1-8 Table 3.3", "e1,T ≥ 1.2 · d0", 1.2 * d0, g.TE1Bottom);
        yield return D("Detailing: T flange edge distance", "EN 1993-1-8 Table 3.3", "e2,T ≥ 1.2 · d0", 1.2 * d0, g.TE2);
        yield return D("Detailing: bolts clear the stem welds", "Fabrication", "p3/2 ≥ tw,T/2 + a·√2 + dm/2",
            g.StemThickness / 2 + g.StemWeldThroat * Math.Sqrt(2) + ep.Bolt.Dm / 2, ep.P3 / 2);
        if (g.EndPlateWeldedToSecondaryFlanges)
        {
            if (ep.NotchTop > 0 || ep.NotchBottom > 0)
                yield return new CheckResult("Detailing: no notch where the end plate is welded to the beam flanges", "Fabrication", "notch = 0",
                    $"notches {ep.NotchTop:0} / {ep.NotchBottom:0} mm", 1, 0, "mm");
            foreach (var c in FlangeWeldFit("end plate", "beam", "top", g.EndPlateStepTop, g.SecondaryFlangeWeldThroat, sec.Tf)) yield return c;
            foreach (var c in FlangeWeldFit("end plate", "beam", "bottom", g.EndPlateStepBottom(sec), g.SecondaryFlangeWeldThroat, sec.Tf)) yield return c;
            if (g.EndPlateWeldSideTop(sec) == FlangeWeldSide.Inside || g.EndPlateWeldSideBottom(sec) == FlangeWeldSide.Inside)
                yield return D("Detailing: room for the beam flange welds (inside)", "Fabrication", "min(bp, b2) − tw2 − 2·r2 ≥ 4·a + 20",
                    4 * g.SecondaryFlangeWeldThroat + 20, Math.Min(ep.Bp, sec.B) - sec.Tw - 2 * sec.R);
            yield return D("Detailing: beam flange welds fit", "Fabrication", "a ≤ 0.7 · min(tf2, tp)", g.SecondaryFlangeWeldThroat, 0.7 * Math.Min(sec.Tf, ep.Tp) + 0.01);
        }
        if (g.TFlangeWeldedToPrimaryFlanges)
        {
            double tip = (pri.B - pri.Tw) / 2;
            yield return D("Detailing: T flange touches the main beam flange tips", "Fabrication", "stem length ≥ (b1 − tw1)/2", tip - 0.01, g.StemLength);
            yield return D("Detailing: T flange touches the main beam flange tips (gap)", "Fabrication", "stem length − (b1 − tw1)/2 ≤ 2 mm",
                g.StemLength - tip, 2);
            foreach (var c in FlangeWeldFit("T flange", "main beam", "top", g.TFlangeTopInPrimary, g.TFlangeWeldThroat, pri.Tf)) yield return c;
            foreach (var c in FlangeWeldFit("T flange", "main beam", "bottom", g.TFlangeStepBottom(pri), g.TFlangeWeldThroat, pri.Tf)) yield return c;
            yield return D("Detailing: T flange to main beam flange welds fit", "Fabrication", "a ≤ 0.7 · min(tf1, tT)", g.TFlangeWeldThroat, 0.7 * Math.Min(pri.Tf, g.TFlange) + 0.01);
        }
        else if (tInZone)
            yield return D("Detailing: T flange beyond the primary flange tips", "Fabrication", "stem length ≥ (b1 − tw1)/2 + 5 (T flange taller than the clear web)",
                (pri.B - pri.Tw) / 2 + 5, g.StemLength);
        else if (epInZone)
            yield return D("Detailing: end plate beyond the primary flange tips", "Fabrication", "stem length + tT ≥ (b1 − tw1)/2 + 5 (end plate taller than the clear web)",
                (pri.B - pri.Tw) / 2 + 5, g.StemLength + g.TFlange);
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
        yield return D("Detailing: stem welds fit the stem", "Fabrication", "a ≤ 0.7 · tw,T", g.StemWeldThroat, 0.7 * g.StemThickness + 0.01);
        if (g.StemWeldedToFlanges)
        {
            yield return D("Detailing: stem fills the clear depth (welded to both flanges)", "Fabrication", "stem height = h1 − 2·tf1",
                pri.H - 2 * pri.Tf, g.StemH + 0.5);
            yield return D("Detailing: stem cope clears the root radius", "Fabrication", "cope ≥ r1", pri.R, g.StemCope);
        }
    }

    public static IEnumerable<CheckResult> Run(PlatformTMembers mem, PlatformTGeometry g, HeaderPlateForces f, NationalAnnex na)
    {
        var pri = mem.Primary;
        foreach (var c in HeaderPlateChecks.Run(AsHeader(mem, g), g.EndPlate, f, na))
        {
            if (c.Name.StartsWith("Bearing on the primary web")) continue;   // the T flange has free edges: checked below
            if (c.Name.StartsWith("Primary web, local shear")) continue;      // T flange height may differ from the end plate: below
            if (c.Name.StartsWith("Secondary web shear at the end plate") || c.Name.StartsWith("Secondary web to end plate welds")) continue;   // web part only, below
            yield return Relabel(c);
        }
        {
            // Bearing on the T flange: same size and bolt layout as the end plate, so the same end and edge distances
            var ep = g.EndPlate;
            var bolt = new Bolts.BoltResistance(ep.Bolt, ep.BoltGrade, na);
            var pos = new Bolts.BoltPosition(true, true, Math.Min(g.TE1Top, g.TE1Bottom), g.TE2, ep.Rows > 1 ? ep.P1 : 0, ep.P3);
            double fb = bolt.Bearing(0, g.TFlange, g.TSteel.Fu(g.TFlange), pos).Rd;
            int nb = 2 * ep.Rows;
            yield return new CheckResult("Bearing on the T flange", "EN 1993-1-8 Table 3.4",
                "VRd = n · Fb,Rd (end bolt values, T flange's own end and edge distances)", $"{nb} · {fb / 1e3:0.0} kN", Math.Abs(f.V), nb * fb, "N");
            // T flange shear on the two vertical planes through the bolt columns, over the T flange's own height
            double fyTf = g.TSteel.Fy(g.TFlange);
            yield return new CheckResult("T flange, shear", "EN 1993-1-1 §6.2.6 (SCI P358)", "VRd = 2 · hT,flange · tf,T · fy / (√3 · γM0)",
                $"2 · {g.TH:0} · {g.TFlange:0}", Math.Abs(f.V), 2 * g.TH * g.TFlange * fyTf / (Math.Sqrt(3) * na.GammaM0), "N");
            // Secondary web and its welds: only the part of the plate that lies on the web carries the shear
            var sec = mem.Secondary;
            double webTop = Math.Max(ep.PlateTopFromBeamTop, Math.Max(ep.NotchTop, sec.Tf + sec.R));
            double webBot = Math.Min(ep.PlateTopFromBeamTop + ep.Hp, sec.H - Math.Max(ep.NotchBottom, sec.Tf + sec.R));
            double hw = Math.Max(0, webBot - webTop);
            double tShear = sec.Tw + ep.WebDoublerThickness, fyW = mem.SecondarySteel.Fy(sec.Tw);
            yield return new CheckResult("Secondary web shear at the end plate", "EN 1993-1-1 §6.2.6 (SCI P358)",
                "VRd = hw · (tw2 + td) · fy / (√3 · γM0), hw = plate depth on the web", $"hw = {hw:0} mm", Math.Abs(f.V), hw * tShear * fyW / (Math.Sqrt(3) * na.GammaM0), "N");
            var wsec = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, ep.Tp), na);
            double lwWeb = Math.Max(2 * (hw - 2 * ep.WeldThroat), 1);
            yield return wsec.Simplified(Math.Sqrt(f.V * f.V + f.N * f.N) / lwWeb, ep.WeldThroat) with { Name = "Secondary web to end plate welds (web part)" };
        }

        if (g.EndPlateWeldedToSecondaryFlanges)
        {
            // Flange welds: the shear stays in the web welds (checked above); the flange welds take the flange share of N
            var sec = mem.Secondary; double af = g.SecondaryFlangeWeldThroat;
            // inside weld (plate flush): inside face of the flange, both sides of the web, within the plate width;
            // outside weld (plate edge in the step): along the plate edge over the flange width
            double LenFor(FlangeWeldSide side) => side == FlangeWeldSide.Outside
                ? Math.Max(Math.Min(g.EndPlate.Bp, sec.B) - 2 * af, 0)
                : Math.Max(Math.Min(g.EndPlate.Bp, sec.B) - sec.Tw - 2 * sec.R - 4 * af, 0);
            double lTop = LenFor(g.EndPlateWeldSideTop(sec)), lBot = LenFor(g.EndPlateWeldSideBottom(sec));
            double nF = Math.Abs(f.N) * 2 * sec.B * sec.Tf / sec.A;
            var wfl = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tf, g.EndPlate.Tp), na);
            if (g.MomentConnection)
            {
                // each flange: flange force from M plus half the flange share of N, on that flange's weld
                double ffl = g.BoltMoment(pri, f.M, f.V) / (sec.H - sec.Tf) + nF / 2;
                yield return wfl.Simplified(ffl / Math.Max(Math.Min(lTop, lBot), 1), af) with { Name = "Beam flange to end plate weld (Ff = MB / (h2 − tf2) + N share, MB = moment at the bolt plane)" };
            }
            else
                yield return wfl.Simplified(nF / Math.Max(lTop + lBot, 1), af) with { Name = "Beam flanges to end plate welds (flange share of N)" };
            if (!g.MomentConnection)
            yield return new CheckResult("End plate welded to the beam flanges: joint stiffer than nominally pinned (informative)", "EN 1993-1-8 §5.2.2",
                "full-depth end plate welded all round gives some moment fixity; check the rotation the frame analysis assumes", "—",
                0, double.PositiveInfinity, "—");
        }
        if (g.TFlangeWeldedToPrimaryFlanges)
            yield return new CheckResult("T flange welded to the main beam flanges (informative)", "—",
                "not counted: V is taken by the stem-to-web welds and V·e by the stem-to-flange welds; these welds will attract some of that load",
                $"a = {g.TFlangeWeldThroat:0} mm, top {g.TFlangeWeldSideTop(pri)}, bottom {g.TFlangeWeldSideBottom(pri)}", 0, double.PositiveInfinity, "—");
        double v = Math.Abs(f.V), l = g.StemH, lWeb = g.StemWebLength, e = g.Eccentricity, t = g.StemThickness;
        double mJ = g.MomentConnection ? Math.Abs(f.M) : 0;
        if (g.MomentConnection)
            foreach (var c in MomentChecks(mem, g, f, na)) yield return c;
        double mStem = v * e + mJ;                       // moment in the stem at the primary web (beam moment adds to V·e)
        string mTxt = g.MomentConnection ? "V · e + |M|" : "V · e";
        double fyT = g.TSteel.Fy(Math.Max(t, g.TFlange));
        // Stem: shear and bending at the weld root (elastic, shear interaction §6.2.8)
        double vRd = lWeb * t * fyT / (Math.Sqrt(3) * na.GammaM0);
        yield return new CheckResult("T stem, shear at the primary web", "EN 1993-1-1 §6.2.6",
            g.StemWeldedToFlanges ? "VRd = (hT − 2·cope) · tw,T · fy / (√3 · γM0)" : "VRd = hT · tw,T · fy / (√3 · γM0)", $"{lWeb:0} · {t:0}", v, vRd, "N");
        double rho = v > 0.5 * vRd ? Math.Pow(2 * v / vRd - 1, 2) : 0;
        yield return new CheckResult("T stem, bending at the primary web", "EN 1993-1-1 §6.2.5, §6.2.8", $"{mTxt} ≤ (1 − ρ) · tw,T · hT² / 6 · fy / γM0",
            $"e = {e:0} mm" + (mJ > 0 ? $", M = {mJ / 1e6:0.00} kNm" : "") + (rho > 0 ? $", ρ = {rho:0.###}" : ""), mStem, (1 - rho) * t * l * l / 6 * fyT / na.GammaM0, "N·mm");
        if (e > t / 0.15 && !g.StemWeldedToFlanges)
        {
            // Long stem: lateral-torsional buckling as a long fin plate (SCI P358), curve d
            double eps = Math.Sqrt(235 / fyT);
            double lam = 2.8 * Math.Sqrt(e * l / (1.5 * t * t)) / (86.8 * eps);
            double phi = 0.5 * (1 + 0.76 * (lam - 0.2) + lam * lam);
            double chi = lam <= 0.2 ? 1 : Math.Min(1, 1 / (phi + Math.Sqrt(phi * phi - lam * lam)));
            yield return new CheckResult("T stem, lateral-torsional buckling (long stem)", "EN 1993-1-1 §6.3.2.2 (SCI P358 long fin plate, curve d)",
                $"{mTxt} ≤ χLT · tw,T · hT² / 6 · fy / γM1, λ̄LT = 2.8·√(e·hT/(1.5·t²)) / (86.8·ε)",
                $"λ̄LT = {lam:0.###}, χLT = {chi:0.###}", mStem, chi * t * l * l / 6 * fyT / na.GammaM1, "N·mm");
        }
        // Stem welds: two lines of length hT, shear V and moment V·e (elastic weld group)
        double lw = lWeb - 2 * g.StemWeldThroat;
        var w = new FilletWeld(mem.PrimarySteel, Math.Min(pri.Tw, t), na);
        double fv = v / (2 * lw), fm;
        if (g.StemWeldedToFlanges)
        {
            // V into the web welds; V·e as a force pair into the welds on the top and bottom flange, along the stem
            fm = 0;
            yield return w.Simplified(fv, g.StemWeldThroat) with { Name = "T stem to primary web welds (V)" };
            double hPair = mStem / (pri.H - 2 * pri.Tf);
            double lwf = Math.Max(2 * g.StemFlangeWeldLength(pri), 1);   // one weld each flange, up to the flange tip
            var wf = new FilletWeld(mem.PrimarySteel, Math.Min(pri.Tf, t), na);
            yield return wf.Simplified(hPair / lwf, g.StemWeldThroat) with { Name = $"T stem to primary flange welds (H = {mTxt} / (h1 − 2·tf1))" };
        }
        else
        {
            fm = mStem / (2 * lw * lw / 6);
            yield return w.Simplified(Math.Sqrt(fv * fv + fm * fm), g.StemWeldThroat) with { Name = $"T stem to primary web welds (V and {mTxt})" };
        }
        // Primary web: local shear at the stem welds and punching (SCI P358 fin plate rule)
        double fyP = mem.PrimarySteel.Fy(pri.Tw), fuP = mem.PrimarySteel.Fu(pri.Tw);
        if (g.FlangeToStemWeldThroat > 0)
        {
            // Built-up T: the bolt force enters the flange and passes into the stem through two fillet welds over hT
            var wfs = new FilletWeld(g.TSteel, Math.Min(t, g.TFlange), na);
            double lfs = Math.Min(l, g.TH) - 2 * g.FlangeToStemWeldThroat;
            yield return wfs.Simplified(v / (2 * lfs), g.FlangeToStemWeldThroat) with { Name = "T flange to stem welds (built-up T)" };
        }
        yield return new CheckResult("Primary web, local shear at the stem", "EN 1993-1-1 §6.2.6 (SCI P358)",
            g.StemWeldedToFlanges ? "VRd = (hT − 2·cope) · tw1 · fy / (√3 · γM0)" : "VRd = hT · tw1 · fy / (√3 · γM0)",
            $"{lWeb:0} · {pri.Tw:0.#}", v, lWeb * pri.Tw * fyP / (Math.Sqrt(3) * na.GammaM0), "N");
        // Primary web around the stem welds: the largest weld force per mm (both lines) must not shear the web out,
        // two shear planes in the web, one each side of the stem
        double fWeb = 2 * Math.Sqrt(fv * fv + fm * fm);
        yield return new CheckResult("Primary web, punching at the stem welds", "EN 1993-1-1 §6.2.6 (local)",
            "2 · fw,max ≤ 2 · tw1 · fu,1 / (√3 · γM2)", $"fw,max = {fWeb / 2:0} N/mm per weld line", fWeb, 2 * pri.Tw * fuP / (Math.Sqrt(3) * na.GammaM2), "N/mm");
        double torHinge = v * (e + pri.Tw / 2);
        if (g.MomentConnection)
            yield return new CheckResult("Torsion into the primary (member check, informative)", "—",
                "stiff joint: T = |M| at the node (Robot); if the joint behaves as a hinge: T = V · (e + tw1/2). Probably semi-rigid: between the two",
                $"T = {mJ / 1e6:0.00} kNm (stiff) … {torHinge / 1e6:0.00} kNm (hinge)", Math.Max(mJ, torHinge), double.PositiveInfinity, "N·mm");
        else
            yield return new CheckResult("Torsion into the primary from V·e (member check, informative)", "—",
                "T = V · (e + tw1/2) must be carried by the primary", $"T = {torHinge / 1e6:0.00} kNm", torHinge, double.PositiveInfinity, "N·mm");
    }

    /// <summary>Moment variant: the end plate and the T flange are bolted together; bolt rows on the tension side work as
    /// T-stubs in both plates (EN 1993-1-8 §6.2.4, Table 6.6 lengths), compression at the other flange of the beam (or the
    /// T flange edge if that is nearer). Mj,Rd = Σ Ft,Rd,i · hi, both bending directions (Robot sign conventions differ at
    /// bar ends). Bolts also take V: shear + tension interaction.</summary>
    static IEnumerable<CheckResult> MomentChecks(PlatformTMembers mem, PlatformTGeometry g, HeaderPlateForces f, NationalAnnex na)
    {
        var sec = mem.Secondary; var ep = g.EndPlate;
        double m = g.BoltMoment(mem.Primary, f.M, f.V);   // at the bolt plane, not Robot's node value
        var bolt = new Bolts.BoltResistance(ep.Bolt, ep.BoltGrade, na);
        double ftRd = bolt.Tension(0).Rd;
        // rows in secondary coordinates (from the beam top)
        var rows = Enumerable.Range(0, ep.Rows).Select(i => ep.PlateTopFromBeamTop + ep.E1 + i * ep.P1).ToArray();
        double tTopSec = ep.PlateTopFromBeamTop + g.TTopFromPlateTop, tBotSec = tTopSec + g.TH;
        double plBot = ep.PlateTopFromBeamTop + ep.Hp;
        // hinge distances m and edge distances e of the two T-stubs (one bolt each side of the web / stem)
        double mEp = ep.P3 / 2 - sec.Tw / 2 - 0.8 * ep.WeldThroat * Math.Sqrt(2), eEp = ep.E2;
        double mT = ep.P3 / 2 - g.StemThickness / 2 - 0.8 * g.StemWeldThroat * Math.Sqrt(2), eT = g.TE2;
        double fyEp = ep.PlateSteel.Fy(ep.Tp), fyT = g.TSteel.Fy(g.TFlange);

        (double mRd, string text, double ftMax) Direction(bool topInTension)
        {
            // compression centre: mid-thickness of the compression flange, limited to the plates' common edge
            double zc = topInTension ? Math.Min(sec.H - sec.Tf / 2, Math.Min(tBotSec, plBot)) : Math.Max(sec.Tf / 2, Math.Max(tTopSec, ep.PlateTopFromBeamTop));
            double zt = topInTension ? sec.Tf / 2 : sec.H - sec.Tf / 2;
            var tRows = rows.Where(z => Math.Abs(z - zt) < Math.Abs(z - zc)).OrderBy(z => Math.Abs(z - zc)).Reverse().ToArray();
            if (tRows.Length == 0) return (0, "no bolt row on the tension side", 0);
            int n = tRows.Length; double p = ep.P1;
            double RowRd(double mm, double e, double tf, double fy, double leffCp, double leffNc) =>
                TStub.Resistance(leffCp, leffNc, tf, fy, mm, e, 2 * ftRd, na).Rd;
            // per row (individual) and the group of all tension rows (Table 6.6: end rows πm + p / 2m + 0.625e + 0.5p, inner 2p / p)
            double sumRd = 0, mRd = 0; var parts = new List<string>();
            double[] rowRd = new double[n];
            for (int i = 0; i < n; i++)
            {
                double fEp = RowRd(mEp, eEp, ep.Tp, fyEp, Math.Min(2 * Math.PI * mEp, 4 * mEp + 1.25 * eEp), 4 * mEp + 1.25 * eEp);
                double fT = RowRd(mT, eT, g.TFlange, fyT, Math.Min(2 * Math.PI * mT, 4 * mT + 1.25 * eT), 4 * mT + 1.25 * eT);
                rowRd[i] = Math.Min(Math.Min(fEp, fT), 2 * ftRd);
            }
            if (n > 1)
            {
                double GroupLeff(double mm, double e, bool cp) => cp
                    ? 2 * (Math.PI * mm + p) + (n - 2) * 2 * p
                    : 2 * (2 * mm + 0.625 * e + 0.5 * p) + (n - 2) * p;
                double gEp = TStub.Resistance(Math.Min(GroupLeff(mEp, eEp, true), GroupLeff(mEp, eEp, false)), GroupLeff(mEp, eEp, false), ep.Tp, fyEp, mEp, eEp, 2 * n * ftRd, na).Rd;
                double gT = TStub.Resistance(Math.Min(GroupLeff(mT, eT, true), GroupLeff(mT, eT, false)), GroupLeff(mT, eT, false), g.TFlange, fyT, mT, eT, 2 * n * ftRd, na).Rd;
                double group = Math.Min(gEp, gT);
                // rows taken from the one furthest from compression; later rows limited by the group
                for (int i = 0; i < n; i++)
                {
                    double take = Math.Max(0, Math.Min(rowRd[i], group - sumRd));
                    rowRd[i] = take; sumRd += take;
                }
            }
            for (int i = 0; i < n; i++)
            {
                double h = Math.Abs(tRows[i] - zc);
                mRd += rowRd[i] * h;
                parts.Add($"{rowRd[i] / 1e3:0.0} kN × {h:0} mm");
            }
            return (mRd, string.Join(" + ", parts), rowRd.Max());
        }
        var hog = Direction(true); var sag = Direction(false);
        var gov = hog.mRd <= sag.mRd ? hog : sag;
        yield return new CheckResult("Moment resistance of the bolted plates", "EN 1993-1-8 §6.2.7.2",
            "MB = max(|M|, |M + |V|·a|), a = tw1/2 + stem + tT (Robot's M is at the main-beam centre line); Mj,Rd = Σ Ft,Rd,i · hi (rows on the tension side; Ft,Rd,i = min(end plate T-stub, T flange T-stub, 2·Ft,Rd, group))",
            $"M = {f.M / 1e6:0.00} kNm, MB = {m / 1e6:0.00} kNm; top in tension: {hog.text} = {hog.mRd / 1e6:0.00} kNm; bottom in tension: {sag.text} = {sag.mRd / 1e6:0.00} kNm",
            m, gov.mRd, "N·mm");
        // bolts: tension in the outer row plus shear shared by all bolts
        double ftEd = gov.mRd > 0 ? m / gov.mRd * gov.ftMax / 2 : double.PositiveInfinity;
        double fvEd = Math.Abs(f.V) / (2 * ep.Rows);
        // prying (EN 1993-1-8 §3.11): the larger from the end plate and the T flange, per bolt
        double leffEpRow = Math.Min(2 * Math.PI * mEp, 4 * mEp + 1.25 * eEp), leffTRow = Math.Min(2 * Math.PI * mT, 4 * mT + 1.25 * eT);
        double q = double.IsInfinity(ftEd) ? 0 : Math.Max(TStub.Prying(ftEd, leffEpRow, ep.Tp, fyEp, mEp, eEp, na), TStub.Prying(ftEd, leffTRow, g.TFlange, fyT, mT, eT, na));
        var bst = bolt.CombinedShearTension(fvEd, ftEd + q);
        // fixed name (the governing list groups by name); the changing Q goes in the substitution
        yield return bst with { Name = "Bolts, shear + tension (outer tension row, with prying)", Substitution = $"Q = {q / 1e3:0.0} kN per bolt (prying); " + bst.Substitution };
        // The row tension passes from the end plate into the beam web, and from the T flange into the stem (Table 6.1 rows 8/…):
        // web/stem in tension over beff = ℓeff of the T-stub, and the welds there take the row tension with V
        double ftRow = 2 * ftEd;
        double beffEp = Math.Min(2 * Math.PI * mEp, 4 * mEp + 1.25 * eEp), beffT = Math.Min(2 * Math.PI * mT, 4 * mT + 1.25 * eT);
        yield return new CheckResult("Beam web in tension at the outer row", "EN 1993-1-8 §6.2.6.8", "Ft,wb,Rd = beff,t,wb · tw2 · fy / γM0, beff = ℓeff (end plate)",
            $"beff = {beffEp:0} mm", ftRow, beffEp * sec.Tw * mem.SecondarySteel.Fy(sec.Tw) / na.GammaM0, "N");
        yield return new CheckResult("T stem in tension at the outer row", "EN 1993-1-8 §6.2.6.8 (as a beam web)", "Ft,Rd = beff · tw,T · fy / γM0, beff = ℓeff (T flange)",
            $"beff = {beffT:0} mm", ftRow, beffT * g.StemThickness * g.TSteel.Fy(g.StemThickness) / na.GammaM0, "N");
        {
            double webTop = Math.Max(ep.PlateTopFromBeamTop, Math.Max(ep.NotchTop, sec.Tf + sec.R));
            double webBot = Math.Min(ep.PlateTopFromBeamTop + ep.Hp, sec.H - Math.Max(ep.NotchBottom, sec.Tf + sec.R));
            double lw = Math.Max(webBot - webTop - 2 * ep.WeldThroat, 1);
            double fv = Math.Sqrt(f.V * f.V + f.N * f.N) / (2 * lw), ft = ftRow / (2 * beffEp);
            var w = new FilletWeld(mem.SecondarySteel, Math.Min(sec.Tw, ep.Tp), na);
            yield return w.Simplified(Math.Sqrt(fv * fv + ft * ft), ep.WeldThroat) with { Name = "Secondary web to end plate welds (V with row tension)" };
        }
        if (g.FlangeToStemWeldThroat > 0)
        {
            double lfs = Math.Max(Math.Min(g.StemH, g.TH) - 2 * g.FlangeToStemWeldThroat, 1);
            double fv = Math.Abs(f.V) / (2 * lfs), ft = ftRow / (2 * beffT);
            var w = new FilletWeld(g.TSteel, Math.Min(g.StemThickness, g.TFlange), na);
            yield return w.Simplified(Math.Sqrt(fv * fv + ft * ft), g.FlangeToStemWeldThroat) with { Name = "T flange to stem welds (V with row tension)" };
        }
        // beam: moment resistance of the section at the joint (member check)
        double mc = sec.WplY * mem.SecondarySteel.Fy(sec.Tf) / na.GammaM0;
        yield return new CheckResult("Beam section moment resistance (member check)", "EN 1993-1-1 §6.2.5", "Mc,Rd = Wpl,y · fy / γM0",
            $"Wpl,y = {sec.WplY / 1e3:0} cm³", m, mc, "N·mm");
        if (!g.EndPlateWeldedToSecondaryFlanges)
            yield return new CheckResult("Moment connection: end plate must be welded to the beam flanges", "Fabrication",
                "the flange forces need a weld to the end plate", "no flange weld", 1, 0, "—");
    }

    /// <summary>Plate edge against a flange end: flush (inside weld) or stepped inside the flange thickness (outside fillet).</summary>
    static IEnumerable<CheckResult> FlangeWeldFit(string plate, string beam, string which, double s, double a, double tf)
    {
        if (s <= 0.5)
        {
            if (s < -0.5)
                yield return new CheckResult($"Detailing: {plate} within the {beam} depth ({which})", "Fabrication", "plate edge not beyond the beam",
                    $"plate {-s:0.#} mm beyond the {which} of the {beam}", 1, 0, "mm");
            yield break;   // flush: inside weld
        }
        yield return D($"Detailing: {plate} to {beam} {which} flange weld (outside, in the step)", "Fabrication", "a · √2 ≤ s (fillet leg fits the step)", a * Math.Sqrt(2), s);
        yield return D($"Detailing: {plate} overlaps the {beam} {which} flange end", "Fabrication", "s ≤ tf − 3", s, tf - 3);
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
        var outcome = GoverningCaseSelector.Select(combos.Select(c => new ForceSet(c.CaseName, c.N, 0, c.V, 0, g.MomentConnection ? c.M : 0, 0)),
            fs => PlatformTChecks.Run(mem, g, byName[fs.CaseName], na));
        return new PlatformTDesign(mem, g, PlatformTChecks.Detailing(mem, g).ToList(), outcome);
    }

    static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>Lightest passing Platform T: the stand-off clears the primary flange tips (no notch); the end plate is
    /// partial depth with at least 2 rows inside the clear web depth of both beams. Bolts 8.8 M16–M24.</summary>
    public static PlatformTDesign Design(PlatformTMembers mem, IReadOnlyList<HeaderPlateForces> combos, NationalAnnex na,
        double secondaryTopDrop = 0, SteelGrade? tSteel = null, bool moment = false)
    {
        tSteel ??= SteelGrade.S355;
        var pri = mem.Primary; var sec = mem.Secondary;
        // Default as Advance Steel: end plate and T flange over the full depth of the beam (within the main beam's depth),
        // stem coped to the clear web depth of the main beam.
        double top = Math.Max(0, -secondaryTopDrop);
        double bottom = Math.Min(sec.H, pri.H - secondaryTopDrop);
        double stemH = pri.H - 2 * (pri.Tf + pri.R) - 10;
        double outstand = (pri.B - pri.Tw) / 2 + 5, tip = (pri.B - pri.Tw) / 2;
        // As Afrim details it: both plates stop a few mm inside the flange thickness, so a 3 mm fillet sits on the outside in
        // the step (leg 4.24 → step 5 mm). Flanges thinner than 8 mm leave no room: plate flush, weld on the inside.
        const double stepA = 3;
        double step = Math.Ceiling(stepA * Math.Sqrt(2));
        bool secFull = top <= 0 && bottom >= sec.H;
        bool secStep = secFull && sec.Tf >= step + 3;
        if (secStep) { top = step; bottom = sec.H - step; }
        double priStep = pri.Tf >= step + 3 ? step : 0;
        string[] bolts = { "M16", "M20", "M24" };
        PlatformTDesign? best = null, fallback = null; double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var name in bolts)
        {
            var b = Bolts.BoltSize.Get(name);
            double e1 = Up5(1.25 * b.D0), p1 = Math.Max(Up5(2.4 * b.D0), 50), e2 = Up5(1.5 * b.D0);
            foreach (var tp in new double[] { 8, 10, 12 }.Where(x => x <= 0.5 * b.D))
            foreach (var aw in new double[] { 4, 5, 6 })
            for (int rows = 2; (rows - 1) * p1 + 2 * e1 <= bottom - top; rows++)
            {
                double p3 = Math.Max(Up5(2.4 * b.D0), Up5(sec.Tw + 2 * aw * Math.Sqrt(2) + b.Dm));
                double bp = p3 + 2 * e2;
                // full depth: spread the end distance so the plate fills top..bottom
                double e1f = Math.Floor(((bottom - top) - (rows - 1) * p1) / 2);
                if (e1f < 1.2 * b.D0) continue;
                // bolts must sit on the web part, clear of the flange welds
                double rowTop = top + e1f, rowBot = top + e1f + (rows - 1) * p1;
                if (rowTop < sec.Tf + sec.R + b.Dm / 2 || rowBot > sec.H - sec.Tf - sec.R - b.Dm / 2) continue;
                var ep0 = new HeaderPlateGeometry(tp, tSteel, b, Bolts.BoltGrade.G8_8, rows, p1, p3, top, e1f, bp, aw, 0, 0, 0, secondaryTopDrop);
                double flangeA = secStep ? stepA : Math.Max(3, Math.Min(aw, Math.Floor(0.7 * Math.Min(sec.Tf, tp))));
                bool found = false;
                foreach (var tf in new double[] { 10, 12, 15 })
                foreach (var tw in new double[] { 10, 12, 15, 20 })
                foreach (var a in new double[] { 5, 6, 8, 10, 12 })
                foreach (var tWeld in new[] { true, false })   // T flange welded to the main beam flange tips (preferred)
                {
                    if (a > 0.7 * tw) continue;
                    // bolts each side of the stem must clear the stem welds on the T flange
                    double p3i = Math.Max(p3, Up5(tw + 2 * a * Math.Sqrt(2) + b.Dm));
                    var ep = ep0 with { P3 = p3i, Bp = p3i + 2 * e2 };
                    bool fullDepth = secStep || (secFull && Math.Min(ep.Bp, sec.B) - sec.Tw - 2 * sec.R >= 4 * flangeA + 20);
                    double stem = Math.Max(Up5(outstand - tf - tp), 30);
                    double stemL = tWeld ? tip : Math.Max(stem, Up5((pri.B - pri.Tw) / 2 + 5));
                    // welded to both flanges by default: the stem sits at tf1 whatever the plate height, and may taper
                    // down to a shorter plate beyond the flange tips
                    bool welded = stemL >= (pri.B - pri.Tw) / 2 - 1 && pri.R + 2 < (pri.H - 2 * pri.Tf) / 4;
                    var g = welded
                        ? new PlatformTGeometry(ep, tf, tw, stemL, a, tSteel, 0, pri.H - 2 * pri.Tf, true, Up5(pri.R + 2))
                        : new PlatformTGeometry(ep, tf, tw, stemL, a, tSteel, 0, Math.Min(stemH, ep.Hp));
                    // full-depth end plate: also welded to the inside of both beam flanges (as Afrim details it)
                    if (fullDepth) g = g with { SecondaryFlangeWeldThroat = flangeA };
                    if (moment) g = g with { MomentConnection = true };
                    if (tWeld)
                    {
                        double th = pri.H - 2 * priStep;
                        g = g with
                        {
                            TFlangeHeight = th, TFlangeTopFromPlateTop = priStep - (ep.PlateTopFromBeamTop + secondaryTopDrop),
                            TFlangeWeldThroat = Math.Min(stepA, Math.Floor(0.7 * Math.Min(pri.Tf, tf))),
                        };
                    }
                    var d = Verify(mem, g, combos, na);
                    double u = Math.Max(d.Outcome.Governing.Where(x => !IsMemberCheck(x)).Select(x => x.Utilization).DefaultIfEmpty(0).Max(),
                                        d.Detailing.Select(x => x.Utilization).DefaultIfEmpty(0).Max());
                    if (u < fallbackU) { fallbackU = u; fallback = d; }
                    if (!(d.Detailing.All(x => x.Passes) && d.Outcome.Governing.Where(x => !IsMemberCheck(x)).All(x => x.Passes))) continue;
                    double score = ep.Hp * ep.Bp * (tp + tf) + ep.Hp * stem * tw + a * a * 300 + rows * 2 * 8_000 + Array.IndexOf(bolts, name) * 10_000 + (tWeld ? 0 : 50_000);
                    if (score < bestScore) { bestScore = score; best = d; }
                    found = true;
                }
                if (found) break;
            }
        }
        return best ?? fallback ?? throw new InvalidOperationException("No Platform T fits these members.");
    }
}
