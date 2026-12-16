using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.Cleat;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of two clip angles on a beam end, to scale in mm. x along the beam, from the face that the
/// angles are bolted to; y sideways; z up from the top of the beam that ends here.
/// </summary>
public static class AngleCleatViews
{
    private const string Angle = "plate:angle", Web = "bolts:web", Face = "bolts:support";

    [Flags]
    private enum Part { None = 0, Angle = 1, WebBolts = 2, FaceBolts = 4, Support = 8, Beam = 16 }

    /// <summary>Which parts to draw in red for a failing check.</summary>
    private static readonly (string Prefix, Part Part)[] Map =
    {
        ("Detailing: cleat", Part.Angle), ("Detailing: ductility", Part.Angle), ("Detailing: pitch", Part.WebBolts | Part.FaceBolts),
        ("Detailing: toe distance, support", Part.Angle | Part.FaceBolts), ("Detailing: toe distance, beam", Part.Angle | Part.WebBolts),
        ("Detailing: nut clearance, support", Part.FaceBolts), ("Detailing: nut clearance, beam", Part.WebBolts), ("Detailing: bolt to", Part.WebBolts), ("Detailing: bolt cross", Part.FaceBolts), ("Detailing: at least", Part.WebBolts | Part.FaceBolts),
        ("Detailing: ", Part.Beam), ("Bolts in the beam", Part.WebBolts), ("Bolts to", Part.FaceBolts), ("Bearing on the beam", Part.Beam), ("Bearing on the cleat", Part.Angle),
        ("Bearing on", Part.Support), ("Cleats", Part.Angle), ("Beam", Part.Beam), ("Notch", Part.Beam), ("Web doubler", Part.Beam), ("Support", Part.Support),
    };
    private static Part Failing(AngleCleatDesign d) => FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Outcome.Governing)).Where(c => !c.Passes)
        .Aggregate(Part.None, (all, c) => all | Map.Where(m => c.Name.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault());

    public static IReadOnlyList<View> All(AngleCleatDesign d) => new[] { Elevation(d), Front(d), Plan(d) };

    /// <summary>Thickness that the bolts to the support go through.</summary>
    private static double Grip(AngleCleatDesign d) => d.Geometry.SupportIsColumnFlange ? d.Members.Support.Tf : d.Members.Support.Tw;
    /// <summary>End of the notches, and of the beam as drawn.</summary>
    private static (double Notch, double Far) Lengths(AngleCleatGeometry g) => (g.Gap + g.NotchLength, Math.Max(g.Angle.Leg, g.Gap + (Strengthened(g) ? 2 : 1) * g.NotchLength) + 80);
    private static bool Strengthened(AngleCleatGeometry g) => g.HasNotchStiffeners || g.WebDoublerThickness > 0;
    /// <summary>Notch stiffeners: bottom and top of each.</summary>
    private static IEnumerable<(double Low, double High)> Stiffeners(AngleCleatDesign d)
    {
        var g = d.Geometry;
        if (!g.HasNotchStiffeners) yield break;
        if (g.NotchTop > 0) yield return (-g.NotchTop - g.NotchStiffenerThickness, -g.NotchTop);
        if (g.NotchBottom > 0) yield return (-d.Members.Secondary.H + g.NotchBottom, -d.Members.Secondary.H + g.NotchBottom + g.NotchStiffenerThickness);
    }
    /// <summary>The web doubler fills the web between the stiffeners or flanges.</summary>
    private static (double Low, double High) Doubler(AngleCleatDesign d)
    {
        var (g, s) = (d.Geometry, d.Members.Secondary);
        double ts = g.HasNotchStiffeners ? g.NotchStiffenerThickness : 0;
        return (g.NotchBottom > 0 ? -s.H + g.NotchBottom + ts : -s.H + s.Tf, g.NotchTop > 0 ? -g.NotchTop - ts : -s.Tf);
    }
    /// <summary>End of the stiffeners and the doubler: as far past the notch as the notch is long.</summary>
    private static double Past2(AngleCleatGeometry g) => g.Gap + 2 * g.NotchLength;
    /// <summary>From the middle of the web to the face that an angle lies on. The doubler is on the side of k = -1.</summary>
    private static double FaceOf(AngleCleatDesign d, int k) => d.Members.Secondary.Tw / 2 + (k < 0 ? d.Geometry.WebDoublerThickness : 0);

    /// <summary>How far a column goes on above and below the beam in the drawing.</summary>
    private const double Past = 90;

    private static View Elevation(AngleCleatDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Support, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        var (notch, far) = Lengths(g);
        double t = v.Text, lift = g.SecondaryTopDrop, top = -g.CleatTopFromBeamTop, low = top - g.Lc, grip = Grip(d), left, bottom;
        var ink = Ink(bad, Part.Support);
        if (g.SupportIsColumnFlange)
        {
            (left, bottom) = (-p.H, -s.H - Past);
            v.Rect(-p.H + p.Tf, bottom, -p.Tf, Past, Tone.Column, ink);
            v.Rect(-p.H, bottom, -p.H + p.Tf, Past, Tone.Column, ink);
            v.Rect(-p.Tf, bottom, 0, Past, Tone.Column, ink);
        }
        else
        {
            double mid = -p.Tw / 2;
            (left, bottom) = (mid - p.B / 2, Math.Min(lift - p.H, -s.H));
            v.Rect(left, lift - p.Tf, mid + p.B / 2, lift, Tone.Column, ink);
            v.Rect(left, lift - p.H, mid + p.B / 2, lift - p.H + p.Tf, Tone.Column, ink);
            v.Rect(-p.Tw, lift - p.H + p.Tf, 0, lift - p.Tf, Tone.Column, ink);
        }

        double upper = -g.NotchTop, under = -s.H + g.NotchBottom;
        var outline = new List<Pt> { new(g.Gap, under), new(g.Gap, upper) };
        if (g.NotchTop > 0) { outline.Add(new(notch, upper)); outline.Add(new(notch, 0)); }
        outline.Add(new(far, 0)); outline.Add(new(far, -s.H));
        if (g.NotchBottom > 0) { outline.Add(new(notch, -s.H)); outline.Add(new(notch, under)); }
        v.Poly(Tone.Beam, Ink(bad, Part.Beam), outline.ToArray());
        v.Line(g.NotchTop > s.Tf ? notch : g.Gap, -s.Tf, far, -s.Tf, Ink(bad, Part.Beam));
        v.Line(g.NotchBottom > s.Tf ? notch : g.Gap, -s.H + s.Tf, far, -s.H + s.Tf, Ink(bad, Part.Beam));

        if (g.WebDoublerThickness > 0)
        {
            var (z0, z1) = Doubler(d);
            v.Part = "plate:doubler";
            v.Rect(g.Gap, z0, Past2(g), z1, Tone.Stiffener, Ink(bad, Part.Beam));
        }
        v.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d)) v.Rect(g.Gap, z0, Past2(g), z1, Tone.Stiffener, Ink(bad, Part.Beam));

        v.Part = Angle;
        v.Rect(0, low, g.Angle.Leg, top, Fill(bad, Part.Angle, Tone.Plate), Ink(bad, Part.Angle));
        v.Line(g.Angle.T, low, g.Angle.T, top, Ink(bad, Part.Angle));
        v.Line(g.Gap, low, g.Gap, top, Stroke.Hidden);   // beam end behind the angle
        double db = g.Bolt.D, w = g.Bolt.Dm / 2;
        foreach (double z in Rows(g))
        {
            v.Part = Face;
            FaceBolt(v, g, grip, z, bad);
            v.Part = Web;
            double r = g.Bolt.D0;
            v.Add(new Circle(new Pt(g.G2, z), w, Tone.None, Ink(bad, Part.WebBolts)));
            v.Add(new Circle(new Pt(g.G2, z), db / 2, Fill(bad, Part.WebBolts, Tone.Bolt), Ink(bad, Part.WebBolts)));
            v.Line(g.G2 - r, z, g.G2 + r, z, Stroke.Centre);
            v.Line(g.G2, z - r, g.G2, z + r, Stroke.Centre);
        }

        double first = Rows(g).First(), last = Rows(g).Last();
        v.Part = Angle;
        v.DimV(top, 0, left - 1.5 * t, left, $"{g.CleatTopFromBeamTop:0.#}");
        v.DimV(first, top, left - 1.5 * t, left, $"{g.E1:0.#}");
        v.DimV(low, last, left - 1.5 * t, left, $"{g.E1:0.#}");
        v.DimV(low, top, left - 4 * t, left, $"{g.Lc:0.#}");
        v.Part = Web;
        if (g.Rows > 1) v.DimV(last, first, left - 1.5 * t, left, g.Rows > 2 ? $"{g.Rows - 1}×{g.P1:0.#}" : $"{g.P1:0.#}");
        v.DimH(0, g.G2, bottom - 2 * t, bottom, $"g2 = {g.G2:0.#}");
        v.Part = g.NotchTop > 0 ? "cut:top" : "cut:bottom";
        if (g.NotchTop > 0 || g.NotchBottom > 0) v.DimH(g.Gap, notch, lift + 1.5 * t, lift, $"{g.NotchLength:0.#}");
        v.Part = "cut:top";
        if (g.NotchTop > 0) v.DimV(upper, 0, far + 1.5 * t, far, $"{g.NotchTop:0.#}");
        v.Part = null;
        v.DimV(under, upper, far + 1.5 * t, far, $"{upper - under:0.#}");
        v.Part = "cut:bottom";
        if (g.NotchBottom > 0) v.DimV(-s.H, under, far + 1.5 * t, far, $"{g.NotchBottom:0.#}");
        v.Part = null;
        if (lift > 0) v.DimV(0, lift, left - 4 * t, left, $"{lift:0.#}");

        double tx = far + 3.5 * t, ty = -t;
        void Note(double x, double z, string text, Part part) { v.Leader(x, z, tx, ty, text, bad.HasFlag(part)); ty -= 1.8 * t; }
        Note(far - 10, -s.Tf / 2, s.Name, Part.Beam);
        v.Part = "stiffener:notch";
        if (Stiffeners(d).Any()) Note(Past2(g) - 8, (Stiffeners(d).First().Low + Stiffeners(d).First().High) / 2, $"2 × {g.NotchStiffenerOutstand:0.#}×{g.NotchStiffenerThickness:0.#} per notch", Part.Beam);
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) Note(Past2(g) - 20, (Doubler(d).Low + Doubler(d).High) / 2, $"web doubler t = {g.WebDoublerThickness:0.#}", Part.Beam);
        v.Part = Angle;
        Note(g.Angle.Leg - 5, top - 5, $"2 × {g.Angle.Name} {g.AngleSteel}", Part.Angle);
        v.Part = Web;
        Note(g.G2, first, $"{g.Rows} × {g.Bolt} {g.BoltGrade}", Part.WebBolts);
        v.Part = Face;
        Note(g.Angle.T + 0.3 * db, last, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", Part.FaceBolts);
        v.Part = null;
        double at = g.SupportIsColumnFlange ? bottom + 12 : lift - p.H + p.Tf / 2, x0 = g.SupportIsColumnFlange ? -p.Tf / 2 : p.B / 2 - 10;
        ty = Math.Min(ty, at);
        Note(x0, at, p.Name, Part.Support);
        return v.Build("Side view of the beam that ends here");
    }

    /// <summary>A bolt through the support leg, seen from the side or from above.</summary>
    private static void FaceBolt(ViewBuilder v, AngleCleatGeometry g, double grip, double at, Part bad)
    {
        double db = g.Bolt.D, w = g.Bolt.Dm / 2;
        var (tone, ink) = (Fill(bad, Part.FaceBolts, Tone.Bolt), Ink(bad, Part.FaceBolts));
        v.Rect(-grip - 1.1 * db, at - db / 2, g.Angle.T, at + db / 2, tone, ink);
        v.Rect(-grip - 0.8 * db, at - w, -grip, at + w, tone, ink);
        v.Rect(g.Angle.T, at - w, g.Angle.T + 0.65 * db, at + w, tone, ink);
        v.Line(-grip - 1.1 * db - 10, at, g.Angle.T + 0.65 * db + 10, at, Stroke.Centre);
    }

    /// <summary>The beam end and the angles seen from the support, without the support.</summary>
    private static View Front(AngleCleatDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Support, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double t = v.Text, web = s.Tw / 2, top = -g.CleatTopFromBeamTop, low = top - g.Lc, side = Math.Max(s.B / 2, FaceOf(d, -1) + g.Angle.Leg), right = web + g.G1, left = -FaceOf(d, -1) - g.G1;

        foreach (var (z0, z1) in new[] { (-s.Tf, 0.0), (-s.H, -s.H + s.Tf) }) v.Rect(-s.B / 2, z0, s.B / 2, z1, Tone.Beam, Ink(bad, Part.Beam));
        v.Rect(-web, -s.H + s.Tf, web, -s.Tf, Tone.Beam, Ink(bad, Part.Beam));
        if (g.SupportIsColumnFlange) foreach (int k in new[] { -1, 1 }) v.Line(k * p.B / 2, -s.H - 25, k * p.B / 2, 25, Stroke.Hidden);   // edges of the column flange
        v.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d))
            foreach (int k in new[] { -1, 1 }) v.Rect(k * web, z0, k * (web + g.NotchStiffenerOutstand), z1, Tone.Stiffener, Ink(bad, Part.Beam));
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) v.Rect(-FaceOf(d, -1), Doubler(d).Low, -web, Doubler(d).High, Tone.Stiffener, Ink(bad, Part.Beam));
        v.Part = Angle;
        foreach (int k in new[] { -1, 1 })
        {
            double f = FaceOf(d, k);
            v.Rect(k * f, low, k * (f + g.Angle.Leg), top, Fill(bad, Part.Angle, Tone.Plate), Ink(bad, Part.Angle));
            v.Line(k * (f + g.Angle.T), low, k * (f + g.Angle.T), top, Stroke.Hidden);   // the other leg behind it
        }
        v.Part = Face;
        foreach (double z in Rows(g))
            foreach (double y in new[] { left, right })
            {
                double r = g.Bolt.D0;
                v.Add(new Circle(new Pt(y, z), r / 2, Tone.None, Ink(bad, Part.FaceBolts)));
                v.Add(new Circle(new Pt(y, z), g.Bolt.D / 2, Fill(bad, Part.FaceBolts, Tone.Bolt), Ink(bad, Part.FaceBolts)));
                v.Line(y - r, z, y + r, z, Stroke.Centre);
                v.Line(y, z - r, y, z + r, Stroke.Centre);
            }
        v.DimH(web, right, -s.H - 2 * t, -s.H, $"g1 = {g.G1:0.#}");
        v.DimH(left, right, -s.H - 4.5 * t, -s.H - 2 * t, $"{right - left:0.#}");
        double first = Rows(g).First(), tx = side + 1.5 * t;
        v.Leader(right, first, tx, first, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.FaceBolts));
        v.Part = Angle;
        v.DimV(low, top, -side - 1.5 * t, -side, $"{g.Lc:0.#}");
        v.Leader(web + g.Angle.Leg - 4, low + 6, tx, low + 6, $"{g.Angle.Name}", bad.HasFlag(Part.Angle));
        v.Part = null;
        return v.Build(g.SupportIsColumnFlange ? "Angles, seen from the column" : "Angles, seen from the other beam");
    }

    private static View Plan(AngleCleatDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Support, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        var (notch, far) = Lengths(g);
        double t = v.Text, web = s.Tw / 2, leg = g.Angle.Leg, half = Math.Max(s.B / 2, FaceOf(d, -1) + leg) + 20, grip = Grip(d), left;
        var ink = Ink(bad, Part.Support);
        if (g.SupportIsColumnFlange)
        {
            left = -p.H; half = Math.Max(half, p.B / 2);
            v.Rect(-p.H, -p.B / 2, -p.H + p.Tf, p.B / 2, Tone.Column, ink);
            v.Rect(-p.H + p.Tf, -p.Tw / 2, -p.Tf, p.Tw / 2, Tone.Column, ink);
            v.Rect(-p.Tf, -p.B / 2, 0, p.B / 2, Tone.Column, ink);
        }
        else
        {
            left = -p.Tw / 2 - p.B / 2;
            v.Rect(-p.Tw, -half, 0, half, Tone.Column, ink);
            foreach (int k in new[] { -1, 1 }) v.Line(-p.Tw / 2 + k * p.B / 2, -half, -p.Tw / 2 + k * p.B / 2, half, Stroke.Hidden);   // flange edges
        }
        double flange = g.NotchTop > 0 ? notch : g.Gap;
        foreach (int k in new[] { -1, 1 }) v.Line(flange, k * s.B / 2, far, k * s.B / 2, Stroke.Hidden);
        v.Line(flange, -s.B / 2, flange, s.B / 2, Stroke.Hidden);
        v.Part = "stiffener:notch";
        if (g.HasNotchStiffeners) foreach (int k in new[] { -1, 1 }) v.Rect(g.Gap, k * web, Past2(g), k * (web + g.NotchStiffenerOutstand), Tone.None, Stroke.Hidden);
        v.Part = null;
        v.Rect(g.Gap, -web, far, web, Tone.Beam, Ink(bad, Part.Beam));
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) v.Rect(g.Gap, -FaceOf(d, -1), Past2(g), -web, Tone.Stiffener, Ink(bad, Part.Beam));
        v.Part = Angle;
        foreach (int k in new[] { -1, 1 })
        {
            double f = FaceOf(d, k);
            v.Poly(Fill(bad, Part.Angle, Tone.Plate), Ink(bad, Part.Angle), new(0, k * f), new(leg, k * f), new(leg, k * (f + g.Angle.T)), new(g.Angle.T, k * (f + g.Angle.T)), new(g.Angle.T, k * (f + leg)), new(0, k * (f + leg)));
        }
        v.Part = Face;
        foreach (int k in new[] { -1, 1 }) FaceBolt(v, g, grip, k * (FaceOf(d, k) + g.G1), bad);
        v.Part = Web;
        double db = g.Bolt.D, w = g.Bolt.Dm / 2, outer = web + g.Angle.T, inner = FaceOf(d, -1) + g.Angle.T;
        var (tone, edge) = (Fill(bad, Part.WebBolts, Tone.Bolt), Ink(bad, Part.WebBolts));
        v.Rect(g.G2 - db / 2, -inner - 1.1 * db, g.G2 + db / 2, outer + 0.65 * db, tone, edge);
        v.Rect(g.G2 - w, -inner - 0.8 * db, g.G2 + w, -inner, tone, edge);
        v.Rect(g.G2 - w, outer, g.G2 + w, outer + 0.65 * db, tone, edge);
        v.Line(g.G2, -inner - 1.1 * db - 10, g.G2, outer + 0.65 * db + 10, Stroke.Centre);

        v.DimH(0, g.G2, -half - 2 * t, -half, $"g2 = {g.G2:0.#}");
        v.Part = null;
        if (g.Gap > 0) v.DimH(0, g.Gap, -half - 4.5 * t, -half - 2 * t, $"gap {g.Gap:0.#}");
        v.Part = Angle;
        v.DimH(g.G2, leg, -half - 2 * t, -half, $"{leg - g.G2:0.#}");
        v.Part = Face;
        v.DimV(web, web + g.G1, left - 1.5 * t, left, $"g1 = {g.G1:0.#}");
        double tx = far + 1.5 * t;
        v.Part = null;
        v.Leader(far - 10, 0, tx, 0, $"{s.Name}, tw = {s.Tw:0.#}", bad.HasFlag(Part.Beam));
        v.Part = Web;
        v.Leader(g.G2, -inner - 0.4 * db, tx, -4 * t, $"{g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.WebBolts));
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) v.Leader(Past2(g) - 10, -web - g.WebDoublerThickness / 2, tx, -2 * t, $"web doubler t = {g.WebDoublerThickness:0.#}", bad.HasFlag(Part.Beam));
        v.Part = Angle;
        v.Leader(leg - 6, web + g.Angle.T / 2, tx, 2 * t, $"2 × {g.Angle.Name}", bad.HasFlag(Part.Angle));
        v.Part = Face;
        v.Leader(g.Angle.T + 0.3 * db, web + g.G1, tx, 4.5 * t, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.FaceBolts));
        v.Part = null;
        v.Leader(g.SupportIsColumnFlange ? -p.Tf / 2 : -p.Tw / 2, (g.SupportIsColumnFlange ? p.B / 2 : half) - 5, tx, half - 5, p.Name, bad.HasFlag(Part.Support));
        return v.Build("Section from above, at the bolts");
    }

    /// <summary>A beam that runs on is cut in front of the angles, or it would hide them.</summary>
    public static View Create3D(AngleCleatDesign d, double yaw = 35, double pitch = 18)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Support, d.Members.Secondary, Failing(d));
        var scene = new Scene3D(yaw, pitch);
        var (notch, far) = Lengths(g);
        far += 40;
        double web = s.Tw / 2, leg = g.Angle.Leg, ta = g.Angle.T, lift = g.SecondaryTopDrop, grip = Grip(d), db = g.Bolt.D, top = -g.CleatTopFromBeamTop, low = top - g.Lc;

        // Beams stay in their own colour: red would hide the bolts. The flat views show them in red.
        if (g.SupportIsColumnFlange)
        {
            scene.Box(-p.Tf, 0, -p.B / 2, p.B / 2, -s.H - Past, Past, Tone.Column);
            scene.Box(-p.H + p.Tf, -p.Tf, -p.Tw / 2, p.Tw / 2, -s.H - Past, Past, Tone.Column);
            scene.Box(-p.H, -p.H + p.Tf, -p.B / 2, p.B / 2, -s.H - Past, Past, Tone.Column);
        }
        else
        {
            double mid = -p.Tw / 2, front = -FaceOf(d, -1) - leg - 8, back = s.B / 2 + 60;
            scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, lift - p.Tf, lift, Tone.Column);
            scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, lift - p.H, lift - p.H + p.Tf, Tone.Column);
            scene.Box(-p.Tw, 0, front, back, lift - p.H + p.Tf, lift - p.Tf, Tone.Column);
        }
        double upper = -Math.Max(g.NotchTop, s.Tf), under = -s.H + Math.Max(g.NotchBottom, s.Tf);
        scene.Box(g.Gap, notch, -web, web, under, upper, Tone.Beam);
        scene.Box(notch, far, -web, web, -s.H + s.Tf, -s.Tf, Tone.Beam);
        scene.Box(g.NotchTop > 0 ? notch : g.Gap, far, -s.B / 2, s.B / 2, -s.Tf, 0, Tone.Beam);
        scene.Box(g.NotchBottom > 0 ? notch : g.Gap, far, -s.B / 2, s.B / 2, -s.H, -s.H + s.Tf, Tone.Beam);

        if (g.WebDoublerThickness > 0)
        {
            scene.Bias = scene.EyeY < 0 ? 4 : -4;   // lies against the web
            scene.Part = "plate:doubler";
            scene.Box(g.Gap, Past2(g), -FaceOf(d, -1), -web, Doubler(d).Low, Doubler(d).High, Tone.Stiffener);
        }
        scene.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d))
            foreach (int k in new[] { -1, 1 })
            {
                scene.Bias = k * scene.EyeY > 0 ? 5 : 0;
                scene.Box(g.Gap, Past2(g), k < 0 ? -web - g.NotchStiffenerOutstand : web, k < 0 ? -web : web + g.NotchStiffenerOutstand, z0, z1, Tone.Stiffener);
            }
        scene.Bias = 0;

        var (plate, webBolt, faceBolt) = (Fill(bad, Part.Angle, Tone.Plate), Fill(bad, Part.WebBolts, Tone.Bolt), Fill(bad, Part.FaceBolts, Tone.Bolt));
        foreach (int k in new[] { -1, 1 })
        {
            bool near = k * scene.EyeY > 0;
            double f = FaceOf(d, k);
            double Low(double a, double b) => Math.Min(k * a, k * b);
            double High(double a, double b) => Math.Max(k * a, k * b);
            scene.Part = Angle;
            scene.Bias = near ? 6 : -6;   // lies against the web
            scene.Box(0, leg, Low(f, f + ta), High(f, f + ta), low, top, plate);
            scene.Bias = scene.EyeX > 0 ? 6 : -6;
            scene.Box(0, ta, Low(f + ta, f + leg), High(f + ta, f + leg), low, top, plate);
            double y = k * (f + g.G1), head = f + ta, long1 = k < 0 ? 0.8 : 0.65;   // nut on one side, head on the other
            foreach (double z in Rows(g))
            {
                scene.Part = Face;
                scene.Bias = scene.EyeX > 0 ? 12 : -12;
                scene.PrismX(y, z, g.Bolt.Dm / 2, 6, ta, ta + 0.65 * db, faceBolt);
                scene.Bias = -scene.Bias;
                scene.PrismX(y, z, g.Bolt.Dm / 2, 6, -grip - 0.8 * db, -grip, faceBolt);
                scene.PrismX(y, z, db / 2, 10, -grip - 1.1 * db, -grip - 0.8 * db, faceBolt);
                scene.Part = Web;
                scene.Bias = near ? 12 : -12;
                scene.PrismY(g.G2, z, g.Bolt.Dm / 2, 6, Low(head, head + long1 * db), High(head, head + long1 * db), webBolt);
                if (k < 0) scene.PrismY(g.G2, z, db / 2, 10, -head - 1.1 * db, -head - 0.8 * db, webBolt);
            }
        }
        (scene.Bias, scene.Part) = (0, null);
        return scene.Build(g.SupportIsColumnFlange ? "3D view (drag to turn)" : "3D view, front beam cut away (drag to turn)");
    }

    private static IEnumerable<double> Rows(AngleCleatGeometry g) => Enumerable.Range(0, g.Rows).Select(i => -g.CleatTopFromBeamTop - g.E1 - i * g.P1);
    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
