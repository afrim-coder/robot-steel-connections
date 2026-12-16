using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of an end plate on a T, to scale in mm. x along the beam that ends here, from the face between the
/// end plate and the T; y sideways; z up from the top of that beam. The end plate side is that of a header plate.
/// </summary>
public static class PlatformTViews
{
    private const string Tee = "plate:tee", Flange = "plate:teeflange", TeeWeld = "weld:tee", PlateWeld = "weld:header";

    [Flags]
    private enum Part { None = 0, Tee = 1, Weld = 2, Primary = 4, Beam = 8, Flange = 16, TipWeld = 32 }

    /// <summary>Which parts to draw in red for a failing check. The first that fits. What is not here belongs to the end plate side.</summary>
    private static readonly (string Text, Part Part)[] Map =
    {
        ("Detailing: T flange to", Part.TipWeld), ("Detailing: T", Part.Flange), ("Detailing: stem welds", Part.Weld), ("Detailing: stem", Part.Tee), ("Detailing: bolts clear the T", Part.Tee), ("Detailing: bolts clear the stem", Part.Tee),
        ("Detailing: top notch", Part.Beam), ("Detailing: bottom notch", Part.Beam), ("Detailing: notch length", Part.Beam), ("Detailing: beam end", Part.Beam),
        ("T stem to", Part.Weld), ("T flange", Part.Flange), ("T ", Part.Tee), ("Bearing on the T", Part.Flange), ("Primary web", Part.Primary),
    };
    private static Part PartOf(CheckResult c) => Map.Where(m => c.Name.StartsWith(m.Text, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault();
    private static Part Failing(PlatformTResult d) => FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Governing)).Where(c => !c.Passes).Aggregate(Part.None, (all, c) => all | PartOf(c));

    /// <summary>The beam that ends here with its plate and bolts, as if bolted to a web as thick as the T flange.</summary>
    private static HeaderPlateDesign EndPlate(PlatformTResult d)
    {
        var (m, t) = (d.Design.Members, d.Sizes.Geometry);
        var face = new ISection("T", m.Primary.H, m.Primary.B, t.TFlange, 0, 0);
        return new HeaderPlateDesign(new HeaderPlateMembers(face, t.TSteel, m.Secondary, m.SecondarySteel), t.EndPlate,
            d.Detailing.Where(c => PartOf(c) == Part.None).ToList(), new GoverningCaseSelector.Outcome(d.Governing.Where(c => PartOf(c) == Part.None).ToList()));
    }

    public static IReadOnlyList<View> All(PlatformTResult d) => new[] { Elevation(d), HeaderPlateViews.Front(EndPlate(d)) with { Title = "End plate, seen from the T" }, Plan(d) };

    private static (double Low, double High) Span(PlatformTResult d) => (-d.Sizes.FlangeTop - d.Sizes.Geometry.TH, -d.Sizes.FlangeTop);

    /// <summary>
    /// The welds between the two plates and the flanges of their beams, from the side, and the parts over the width.
    /// On the outside along the edge of the plate, or on the inside of the flange, at both sides of the web.
    /// </summary>
    private static IEnumerable<(string Part, Pt[] Shape, (double Y0, double Y1)[] Along)> FlangeWelds(PlatformTResult d)
    {
        var (t, g, p, s) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary, d.Design.Members.Secondary);
        // x: the face of the plate that the beam stands against, out: the way to the beam
        IEnumerable<(string, Pt[], (double, double)[])> Of(string part, double x, int outward, double a, double width, ISection b, double beamTop, double step, double stepLow, FlangeWeldSide high, FlangeWeldSide low)
        {
            double leg = a * Math.Sqrt(2), reach = Math.Min(width, b.B) / 2, root = b.Tw / 2 + b.R;
            foreach (var (side, way, edge, inner) in new[] { (high, 1, beamTop - step, beamTop - b.Tf), (low, -1, beamTop - b.H + stepLow, beamTop - b.H + b.Tf) })
            {
                if (side == FlangeWeldSide.Outside) yield return (part, new Pt[] { new(x, edge), new(x, edge + way * leg), new(x - outward * leg, edge) }, new[] { (-reach, reach) });
                if (side == FlangeWeldSide.Inside && reach > root) yield return (part, new Pt[] { new(x, inner), new(x + outward * leg, inner), new(x, inner - way * leg) }, new[] { (-reach, -root), (root, reach) });
            }
        }
        var all = Enumerable.Empty<(string, Pt[], (double, double)[])>();
        if (t.EndPlateWeldedToSecondaryFlanges)
            all = all.Concat(Of(PlateWeld, g.Tp, 1, t.SecondaryFlangeWeldThroat, g.Bp, s, 0, t.EndPlateStepTop, t.EndPlateStepBottom(s), t.EndPlateWeldSideTop(s), t.EndPlateWeldSideBottom(s)));
        if (t.TFlangeWeldedToPrimaryFlanges)
            all = all.Concat(Of(TeeWeld, -t.TFlange, -1, t.TFlangeWeldThroat, t.TB, p, g.SecondaryTopDrop, t.TFlangeTopInPrimary, t.TFlangeStepBottom(p), t.TFlangeWeldSideTop(p), t.TFlangeWeldSideBottom(p)));
        return all;
    }
    private static Tone FlangeWeldTone(PlatformTResult d, string part) =>
        d.Detailing.Concat(d.Governing).Any(c => !c.Passes && (part == TeeWeld ? PartOf(c) == Part.TipWeld : new[] { "Detailing: end plate to", "Detailing: beam flange welds", "Beam flanges to" }.Any(n => c.Name.StartsWith(n, StringComparison.Ordinal)))) ? Tone.Fail : Tone.Weld;
    private static bool Strengthened(HeaderPlateGeometry g) => g.HasNotchStiffeners || g.WebDoublerThickness > 0;
    private static double Far(HeaderPlateGeometry g) => Math.Max(g.Tp + g.NotchLength + (Strengthened(g) ? g.NotchStiffenerExtension : 0), 100) + 60;

    /// <summary>The stem from the side: at the web between the flanges, past the flange tips not higher than the T flange.</summary>
    private static Pt[] Stem(PlatformTResult d)
    {
        var (t, g, p) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary);
        double back = -t.TFlange, web = back - t.StemLength;
        var (low, top) = Span(d);
        if (!t.StemWeldedToFlanges)
        {
            double off = (top - low - t.StemH) / 2;
            return new Pt[] { new(web, low + off), new(back, low + off), new(back, top - off), new(web, top - off) };
        }
        double upper = g.SecondaryTopDrop - p.Tf, under = g.SecondaryTopDrop - p.H + p.Tf, tip = web + Math.Min(t.StemLength, (p.B - p.Tw) / 2), cut = Math.Min(t.StemCope, tip - web);
        var all = new List<Pt> { new(web, under + cut), new(web + cut, under) };
        if (tip > web + cut) all.Add(new(tip, under));
        if (tip < back) all.Add(new(back, Math.Max(under, low)));
        if (tip < back) all.Add(new(back, Math.Min(upper, top)));
        if (tip > web + cut) all.Add(new(tip, upper));
        all.Add(new(web + cut, upper)); all.Add(new(web, upper - cut));
        return all.ToArray();
    }
    /// <summary>The welds between the stem and the beam that runs on, from the side.</summary>
    private static IEnumerable<(double X0, double X1, double Z0, double Z1)> StemWelds(PlatformTResult d)
    {
        var (t, g, p) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary);
        double web = -t.TFlange - t.StemLength, a = t.StemWeldThroat, leg = a * Math.Sqrt(2), top = g.SecondaryTopDrop - t.StemTopInPrimary(p);
        if (!t.StemWeldedToFlanges) { yield return (web, web + leg, top - t.StemH + a, top - a); yield break; }
        double upper = g.SecondaryTopDrop - p.Tf, under = g.SecondaryTopDrop - p.H + p.Tf, cut = t.StemCope, tip = web + Math.Min(t.StemLength, (p.B - p.Tw) / 2);
        yield return (web, web + leg, under + cut, upper - cut);
        if (tip - a <= web + cut + a) yield break;
        yield return (web + cut + a, tip - a, upper - leg, upper);
        yield return (web + cut + a, tip - a, under, under + leg);
    }

    private static View Elevation(PlatformTResult d)
    {
        var (t, g, p, s, bad) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary, d.Design.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double tx = v.Text, back = -t.TFlange, web = back - t.StemLength, mid = web - p.Tw / 2, lift = g.SecondaryTopDrop, top = -g.PlateTopFromBeamTop, low = top - g.Hp, far = Far(g);
        var (tlow, ttop) = Span(d);
        double left = mid - p.B / 2, bottom = Math.Min(lift - p.H, -s.H);
        var ink = Ink(bad, Part.Primary);
        v.Rect(left, lift - p.Tf, mid + p.B / 2, lift, Tone.Column, ink);
        v.Rect(left, lift - p.H, mid + p.B / 2, lift - p.H + p.Tf, Tone.Column, ink);
        v.Rect(web - p.Tw, lift - p.H + p.Tf, web, lift - p.Tf, Tone.Column, ink);

        v.Part = Tee;
        v.Poly(Fill(bad, Part.Tee, Tone.Stiffener), Ink(bad, Part.Tee), Stem(d));
        v.Part = Flange;
        v.Rect(back, tlow, 0, ttop, Fill(bad, Part.Flange, Tone.Stiffener), Ink(bad, Part.Flange));
        v.Part = TeeWeld;
        foreach (var w in StemWelds(d)) v.Rect(w.X0, w.Z0, w.X1, w.Z1, Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        v.Part = null;
        HeaderPlateViews.EndingBeamOn(v, EndPlate(d), far, bad.HasFlag(Part.Beam));
        foreach (var w in FlangeWelds(d)) { v.Part = w.Part; v.Poly(FlangeWeldTone(d, w.Part), Stroke.None, w.Shape); }   // too small for an outline
        v.Part = null;

        double upper = -g.NotchTop, under = -s.H + g.NotchBottom, notch = g.Tp + g.NotchLength;
        v.Part = Tee;
        v.DimH(web, back, bottom - 2 * tx, bottom, $"{t.StemLength:0.#}");
        v.Part = Flange;
        v.DimV(tlow, ttop, left - 1.5 * tx, left, $"{t.TH:0.#}");
        if (ttop < -0.5) v.DimV(ttop, 0, left - 1.5 * tx, left, $"{-ttop:0.#}");
        v.Part = g.NotchTop > 0 ? "cut:top" : "cut:bottom";
        if (g.NotchTop > 0 || g.NotchBottom > 0) v.DimH(g.Tp, notch, bottom - 2 * tx, bottom, $"{g.NotchLength:0.#}");
        v.Part = g.HasNotchStiffeners ? "stiffener:notch" : "plate:doubler";
        if (Strengthened(g)) v.DimH(notch, notch + g.NotchStiffenerExtension, bottom - 2 * tx, bottom, $"{g.NotchStiffenerExtension:0.#}");
        v.Part = "cut:top";
        if (g.NotchTop > 0) v.DimV(upper, 0, far + 1.5 * tx, far, $"{g.NotchTop:0.#}");
        v.Part = null;
        v.DimV(under, upper, far + 1.5 * tx, far, $"{upper - under:0.#}");
        v.Part = "cut:bottom";
        if (g.NotchBottom > 0) v.DimV(-s.H, under, far + 1.5 * tx, far, $"{g.NotchBottom:0.#}");
        v.Part = null;
        if (lift > 0) v.DimV(0, lift, left - 4 * tx, left, $"{lift:0.#}");

        double nx = far + 3.5 * tx, ny = -0.5 * tx;
        void Note(string? part, double x, double z, string text, bool fail) { v.Part = part; v.Leader(x, z, nx, ny, text, fail); ny -= 1.8 * tx; v.Part = null; }
        Note(null, far - 10, -s.Tf / 2, s.Name, bad.HasFlag(Part.Beam));
        if (g.HasNotchStiffeners && g.NotchTop > 0) Note("stiffener:notch", notch + g.NotchStiffenerExtension - 8, upper - g.NotchStiffenerThickness / 2, $"2 × {g.NotchStiffenerOutstand:0.#}×{g.NotchStiffenerThickness:0.#} per notch", false);
        if (g.WebDoublerThickness > 0) Note("plate:doubler", notch + g.NotchStiffenerExtension - 20, upper - 35, $"web doubler t = {g.WebDoublerThickness:0.#}", false);
        Note("bolts:header", g.Tp + 0.3 * g.Bolt.D, top - g.E1, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", false);
        Note("plate:header", g.Tp / 2, low + 12, $"plate t = {g.Tp:0.#}, {g.PlateSteel}", false);
        Note(Flange, back / 2, tlow + 5, d.Sizes.CutFrom is { } cut ? $"T from {cut.Name}" : $"T flange t = {t.TFlange:0.#}", bad.HasFlag(Part.Flange));
        Note(Tee, back - t.StemLength * 0.4, (low + top) / 2 - 12, $"stem t = {t.StemThickness:0.#}, {t.StemH:0.#} high", bad.HasFlag(Part.Tee));
        var weld = StemWelds(d).First();
        Note(TeeWeld, (weld.X0 + weld.X1) / 2, weld.Z0 + 10, $"a = {t.StemWeldThroat:0.#} both sides", bad.HasFlag(Part.Weld));
        foreach (var (part, name) in new[] { (TeeWeld, "T flange"), (PlateWeld, "plate") })
            if (FlangeWelds(d).LastOrDefault(w => w.Part == part).Shape is { } at)
                Note(part, at.Average(q => q.X), at.Average(q => q.Y), $"{name} to flanges a = {(part == TeeWeld ? t.TFlangeWeldThroat : t.SecondaryFlangeWeldThroat):0.#}", false);
        ny = Math.Min(ny, lift - p.H + p.Tf / 2);
        Note(null, mid + p.B / 2 - 6, lift - p.H + p.Tf / 2, p.Name, bad.HasFlag(Part.Primary));
        return v.Build("Side view of the beam that ends here");
    }

    private static View Plan(PlatformTResult d)
    {
        var (t, g, p, s, bad) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary, d.Design.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double tx = v.Text, back = -t.TFlange, web = back - t.StemLength, mid = web - p.Tw / 2, width = t.TB, half = Math.Max(Math.Max(g.Bp, width), s.B) / 2 + 20, far = Far(g), stem = t.StemThickness / 2;
        v.Rect(web - p.Tw, -half, web, half, Tone.Column, Ink(bad, Part.Primary));
        foreach (int k in new[] { -1, 1 }) v.Line(mid + k * p.B / 2, -half, mid + k * p.B / 2, half, Stroke.Hidden);   // flange edges

        v.Part = Tee;
        var (fill, ink) = (Fill(bad, Part.Tee, Tone.Stiffener), Ink(bad, Part.Tee));
        v.Rect(web, -stem, back, stem, fill, ink);
        v.Part = Flange;
        v.Rect(back, -width / 2, 0, width / 2, Fill(bad, Part.Flange, Tone.Stiffener), Ink(bad, Part.Flange));
        double corner = d.Sizes.CutFrom?.R ?? t.FlangeToStemWeldThroat * Math.Sqrt(2), leg = t.StemWeldThroat * Math.Sqrt(2);
        foreach (int k in new[] { -1, 1 })
            v.Poly(d.Sizes.CutFrom is null && !bad.HasFlag(Part.Tee) ? Tone.Weld : fill, ink, new(back, k * stem), new(back - corner, k * stem), new(back, k * (stem + corner)));
        v.Part = TeeWeld;
        foreach (int k in new[] { -1, 1 })
            v.Poly(Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld), new(web, k * stem), new(web + leg, k * stem), new(web, k * (stem + leg)));
        v.Part = null;
        HeaderPlateViews.EndingBeamFromAboveOn(v, EndPlate(d), far, bad.HasFlag(Part.Beam));

        double left = mid - p.B / 2;
        v.Part = Tee;
        v.DimH(web, back, -half - 2 * tx, -half, $"{t.StemLength:0.#}");
        v.Part = Flange;
        v.DimV(-width / 2, width / 2, left - 4 * tx, left, $"{width:0.#}");
        v.Part = "plate:header";
        v.DimH(0, g.Tp, -half - 2 * tx, -half, $"{g.Tp:0.#}");
        v.Part = "bolts:header";
        v.DimV(-g.P3 / 2, g.P3 / 2, left - 1.5 * tx, left, $"p3 = {g.P3:0.#}");
        v.Part = null;
        double nx = far + 1.5 * tx;
        v.Leader(web - p.Tw / 2, half - 8, nx, half - 8, $"{p.Name}, tw = {p.Tw:0.#}", bad.HasFlag(Part.Primary));
        v.Leader(far - 10, 0, nx, 0, $"{s.Name}, tw = {s.Tw:0.#}", bad.HasFlag(Part.Beam));
        v.Part = "bolts:header";
        v.Leader(g.Tp + 0.3 * g.Bolt.D, g.P3 / 2, nx, 2.2 * tx, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}");
        v.Part = Tee;
        v.Leader(back - t.StemLength / 2, 0, nx, -2.2 * tx, d.Sizes.CutFrom is { } cut ? $"T from {cut.Name}" : $"T stem t = {t.StemThickness:0.#}, flange t = {t.TFlange:0.#}", bad.HasFlag(Part.Tee));
        v.Part = null;
        return v.Build("Section from above, at the bolts");
    }

    /// <summary>The beam that runs on goes on at both sides of the T.</summary>
    public static View Create3D(PlatformTResult d, double yaw = 35, double pitch = 18)
    {
        var (t, g, p, s, bad) = (d.Sizes.Geometry, d.Sizes.Geometry.EndPlate, d.Design.Members.Primary, d.Design.Members.Secondary, Failing(d));
        var scene = new Scene3D(yaw, pitch);
        double back = -t.TFlange, web = back - t.StemLength, mid = web - p.Tw / 2, lift = g.SecondaryTopDrop, width = t.TB, rear = Math.Max(s.B, Math.Max(width, g.Bp)) / 2 + 60, front = -rear;
        var (low, top) = Span(d);
        double stem = t.StemThickness / 2, leg = t.StemWeldThroat * Math.Sqrt(2);
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, rear, lift - p.Tf, lift, Tone.Column);
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, rear, lift - p.H, lift - p.H + p.Tf, Tone.Column);
        scene.Box(web - p.Tw, web, front, rear, lift - p.H + p.Tf, lift - p.Tf, Tone.Column);

        var fill = Fill(bad, Part.Tee, Tone.Stiffener);
        scene.Part = Tee;
        scene.SlabY(Stem(d), -stem, stem, fill);
        scene.Part = Flange;
        scene.Box(back, 0, -width / 2, width / 2, low, top, Fill(bad, Part.Flange, Tone.Stiffener));
        scene.Part = TeeWeld;
        foreach (int k in new[] { -1, 1 })
        {
            scene.Bias = k * scene.EyeY > 0 ? 5 : -5;
            foreach (var w in StemWelds(d)) scene.Box(w.X0, w.X1, Math.Min(k * stem, k * (stem + leg)), Math.Max(k * stem, k * (stem + leg)), w.Z0, w.Z1, Fill(bad, Part.Weld, Tone.Weld));
        }
        (scene.Bias, scene.Part) = (0, null);
        HeaderPlateViews.EndingBeam(scene, EndPlate(d));
        scene.Bias = 6;
        foreach (var w in FlangeWelds(d))
        {
            scene.Part = w.Part;
            foreach (var (y0, y1) in w.Along) scene.SlabY(w.Shape, y0, y1, FlangeWeldTone(d, w.Part));
        }
        (scene.Bias, scene.Part) = (0, null);
        return scene.Build("3D view (drag to turn)");
    }

    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
