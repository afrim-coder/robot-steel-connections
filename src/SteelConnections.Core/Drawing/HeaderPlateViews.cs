using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.HeaderPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a header plate between two beams, to scale in mm. x along the beam that ends here, from the web face
/// of the beam that runs on; y along the beam that runs on; z up from the top of the beam that ends here.
/// </summary>
public static class HeaderPlateViews
{
    [Flags]
    private enum Part { None = 0, Plate = 1, Bolts = 2, Weld = 4, Primary = 8, Secondary = 16 }

    /// <summary>Which parts to draw in red for a failing check.</summary>
    private static readonly (string Prefix, Part Part)[] Map =
    {
        ("Detailing: plate", Part.Plate), ("Detailing: ductility", Part.Plate), ("Detailing: top notch", Part.Secondary), ("Detailing: bottom notch", Part.Secondary),
        ("Detailing: notch", Part.Secondary), ("Detailing: end plate to", Part.Weld), ("Detailing: end plate", Part.Plate), ("Detailing: room for the beam flange welds", Part.Weld), ("Detailing: beam flange welds", Part.Weld), ("Detailing: e", Part.Plate | Part.Bolts), ("Detailing: ", Part.Bolts),
        ("Bolt group", Part.Bolts), ("Bolts, shear", Part.Bolts), ("Moment resistance of the bolted plates", Part.Plate | Part.Bolts), ("Moment connection: end plate", Part.Weld), ("Beam flange to end plate", Part.Weld), ("Beam web", Part.Secondary), ("Bearing on the end plate", Part.Plate), ("Bearing on the primary", Part.Primary), ("End plate", Part.Plate),
        ("Secondary web to end plate", Part.Weld), ("Beam flanges to end plate", Part.Weld), ("Secondary", Part.Secondary), ("Notched secondary", Part.Secondary), ("Notch stiffener", Part.Secondary), ("Primary", Part.Primary),
    };
    private static Part Failing(HeaderPlateDesign d) => FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Outcome.Governing)).Where(c => !c.Passes)
        .Aggregate(Part.None, (all, c) => all | Map.Where(m => c.Name.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault());

    public static IReadOnlyList<View> All(HeaderPlateDesign d) => new[] { Elevation(d), Front(d), Plan(d) };

    /// <summary>End of the notch, of the strengthening, and of the beam as drawn.</summary>
    private static (double Notch, double Past, double Far) Lengths(HeaderPlateGeometry g, double reach = 0)
    {
        double notch = g.Tp + g.NotchLength, past = notch + g.NotchStiffenerExtension;
        return (notch, past, Math.Max(reach, (Strengthened(g) ? past : Math.Max(notch, 100)) + 60));
    }
    private static bool Strengthened(HeaderPlateGeometry g) => g.HasNotchStiffeners || g.WebDoublerThickness > 0;

    /// <summary>Notch stiffeners: bottom and top of each.</summary>
    private static IEnumerable<(double Low, double High)> Stiffeners(HeaderPlateDesign d)
    {
        var g = d.Geometry;
        if (!g.HasNotchStiffeners) yield break;
        if (g.NotchTop > 0) yield return (-g.NotchTop - g.NotchStiffenerThickness, -g.NotchTop);
        if (g.NotchBottom > 0) yield return (-d.Members.Secondary.H + g.NotchBottom, -d.Members.Secondary.H + g.NotchBottom + g.NotchStiffenerThickness);
    }

    /// <summary>The web doubler fills the web between the stiffeners or flanges.</summary>
    private static (double Low, double High) Doubler(HeaderPlateDesign d)
    {
        var (g, s) = (d.Geometry, d.Members.Secondary);
        double ts = g.HasNotchStiffeners ? g.NotchStiffenerThickness : 0;
        return (g.NotchBottom > 0 ? -s.H + g.NotchBottom + ts : -s.H + s.Tf, g.NotchTop > 0 ? -g.NotchTop - ts : -s.Tf);
    }

    /// <summary>Bottom and top of the weld: on the flat part of the web, also when the plate is higher.</summary>
    private static (double Low, double High) WeldOf(HeaderPlateDesign d)
    {
        var (g, s) = (d.Geometry, d.Members.Secondary);
        double top = -g.PlateTopFromBeamTop, root = s.Tf + s.R;
        return (Math.Max(top - g.Hp + g.WeldThroat, -s.H + root), Math.Min(top - g.WeldThroat, -root));
    }

    private static View Elevation(HeaderPlateDesign d)
    {
        var v = new ViewBuilder();
        ElevationOn(v, d);
        return v.Build("Side view of the beam that ends here");
    }

    /// <param name="hanging">Height of what is drawn under the beams: the dimensions go below it.</param>
    /// <param name="reach">Draw the beam at least to here.</param>
    /// <param name="bothSides">The same beam ends on the other side.</param>
    internal static void ElevationOn(ViewBuilder v, HeaderPlateDesign d, double hanging = 0, double reach = 0, bool bothSides = false)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var (notch, past, far) = Lengths(g, reach);
        double t = v.Text, leg = g.WeldThroat * Math.Sqrt(2), mid = -p.Tw / 2, lift = g.SecondaryTopDrop, top = -g.PlateTopFromBeamTop, low = top - g.Hp;

        // The beam that runs on, cut through
        v.Rect(mid - p.B / 2, lift - p.Tf, mid + p.B / 2, lift, Tone.Column, Ink(bad, Part.Primary));
        v.Rect(mid - p.B / 2, lift - p.H, mid + p.B / 2, lift - p.H + p.Tf, Tone.Column, Ink(bad, Part.Primary));
        v.Rect(-p.Tw, lift - p.H + p.Tf, 0, lift - p.Tf, Tone.Column, Ink(bad, Part.Primary));

        double upper = -g.NotchTop, under = -s.H + g.NotchBottom;
        if (bothSides) { v.Flip = -p.Tw; EndingBeamOn(v, d, far); v.Flip = null; }
        EndingBeamOn(v, d, far);

        double bottom = Math.Min(lift - p.H, -s.H) - hanging, left = mid - p.B / 2;
        v.Part = g.NotchTop > 0 ? "cut:top" : "cut:bottom";
        if (g.NotchTop > 0 || g.NotchBottom > 0) v.DimH(g.Tp, notch, bottom - 2 * t, bottom, $"{g.NotchLength:0.#}");
        v.Part = g.HasNotchStiffeners ? "stiffener:notch" : "plate:doubler";
        if (Strengthened(g)) v.DimH(notch, past, bottom - 2 * t, bottom, $"{g.NotchStiffenerExtension:0.#}");
        v.Part = "cut:top";
        if (g.NotchTop > 0) v.DimV(upper, 0, far + 1.5 * t, far, $"{g.NotchTop:0.#}");
        v.Part = null;
        v.DimV(under, upper, far + 1.5 * t, far, $"{upper - under:0.#}");
        v.Part = "cut:bottom";
        if (g.NotchBottom > 0) v.DimV(-s.H, under, far + 1.5 * t, far, $"{g.NotchBottom:0.#}");
        v.Part = null;
        if (lift > 0) v.DimV(0, lift, left - 1.5 * t, left, $"{lift:0.#}");

        double tx = far + 3.5 * t, step = 1.8 * t, ty = -0.5 * t;
        void Note(double x, double z, string text, Part part) { v.Leader(x, z, tx, ty, text, bad.HasFlag(part)); ty -= step; }
        Note(far - 10, -s.Tf / 2, s.Name, Part.Secondary);
        v.Part = "stiffener:notch";
        if (g.HasNotchStiffeners && Stiffeners(d).Any())
            Note(past - 8, (Stiffeners(d).First().Low + Stiffeners(d).First().High) / 2, $"2 × {g.NotchStiffenerOutstand:0.#}×{g.NotchStiffenerThickness:0.#} per notch", Part.Secondary);
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) Note(past - 20, (Doubler(d).Low + Doubler(d).High) / 2, $"web doubler t = {g.WebDoublerThickness:0.#}", Part.Secondary);
        v.Part = "plate:header";
        Note(g.Tp / 2, low + 8, $"plate t = {g.Tp:0.#}, {g.PlateSteel}", Part.Plate);
        v.Part = "weld:header";
        Note(g.Tp + leg / 2, low + 14, $"a = {g.WeldThroat:0.#} both sides", Part.Weld);
        v.Part = null;
        ty = Math.Min(ty, lift - p.H + p.Tf / 2);
        Note(mid + p.B / 2 - 6, lift - p.H + p.Tf / 2, p.Name, Part.Primary);
    }

    /// <summary>The beam that ends here from the side, with its notches and what strengthens them, its plate and bolts.</summary>
    /// <param name="failed">The beam fails a check that is not in this design.</param>
    internal static void EndingBeamOn(ViewBuilder v, HeaderPlateDesign d, double far, bool failed = false)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d) | (failed ? Part.Secondary : Part.None));
        var (notch, past, _) = Lengths(g);
        double leg = g.WeldThroat * Math.Sqrt(2), top = -g.PlateTopFromBeamTop, low = top - g.Hp, upper = -g.NotchTop, under = -s.H + g.NotchBottom;

        var outline = new List<Pt> { new(g.Tp, under), new(g.Tp, upper) };
        if (g.NotchTop > 0) { outline.Add(new(notch, upper)); outline.Add(new(notch, 0)); }
        outline.Add(new(far, 0)); outline.Add(new(far, -s.H));
        if (g.NotchBottom > 0) { outline.Add(new(notch, -s.H)); outline.Add(new(notch, under)); }
        v.Poly(Tone.Beam, Ink(bad, Part.Secondary), outline.ToArray());
        v.Line(g.NotchTop > s.Tf ? notch : g.Tp, -s.Tf, far, -s.Tf, Ink(bad, Part.Secondary));
        v.Line(g.NotchBottom > s.Tf ? notch : g.Tp, -s.H + s.Tf, far, -s.H + s.Tf, Ink(bad, Part.Secondary));
        if (g.WebDoublerThickness > 0)
        {
            var (z0, z1) = Doubler(d);
            v.Part = "plate:doubler";
            v.Rect(g.Tp, z0, past, z1, Tone.Stiffener, Ink(bad, Part.Secondary));
            for (double x = g.Tp - (z1 - z0) + 15; x < past; x += 15)   // hatched, to tell it from the web
            {
                double a = Math.Max(0, g.Tp - x), b = Math.Min(z1 - z0, past - x);
                if (b > a) v.Line(x + a, z0 + a, x + b, z0 + b, Stroke.Centre);
            }
        }
        v.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d)) v.Rect(g.Tp, z0, past, z1, Tone.Stiffener, Ink(bad, Part.Secondary));

        v.Part = "plate:header";
        v.Rect(0, low, g.Tp, top, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        v.Part = "weld:header";
        v.Rect(g.Tp, WeldOf(d).Low, g.Tp + leg, WeldOf(d).High, Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        var (tone, ink, db, w) = (Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts), g.Bolt.D, g.Bolt.Dm / 2);
        v.Part = "bolts:header";
        foreach (double z in Rows(g))
        {
            v.Rect(-p.Tw - 1.1 * db, z - db / 2, g.Tp, z + db / 2, tone, ink);
            v.Rect(-p.Tw - 0.8 * db, z - w, -p.Tw, z + w, tone, ink);
            v.Rect(g.Tp, z - w, g.Tp + 0.65 * db, z + w, tone, ink);
            v.Line(-p.Tw - 1.1 * db - 10, z, g.Tp + 0.65 * db + 10, z, Stroke.Centre);
        }
        v.Part = null;
    }

    /// <summary>The plate seen from the beam that runs on, without that beam.</summary>
    internal static View Front(HeaderPlateDesign d)
    {
        var (g, s, bad) = (d.Geometry, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double t = v.Text, top = -g.PlateTopFromBeamTop, low = top - g.Hp, side = Math.Max(s.B, g.Bp) / 2;

        foreach (var (z0, z1) in new[] { (-s.Tf, 0.0), (-s.H, -s.H + s.Tf) }) v.Rect(-s.B / 2, z0, s.B / 2, z1, Tone.Beam, Ink(bad, Part.Secondary));
        v.Rect(-s.Tw / 2, -s.H + s.Tf, s.Tw / 2, -s.Tf, Tone.Beam, Ink(bad, Part.Secondary));
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) v.Rect(-s.Tw / 2 - g.WebDoublerThickness, Doubler(d).Low, -s.Tw / 2, Doubler(d).High, Tone.Stiffener, Ink(bad, Part.Secondary));
        v.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d))
            foreach (int k in new[] { -1, 1 }) v.Rect(k * s.Tw / 2, z0, k * (s.Tw / 2 + g.NotchStiffenerOutstand), z1, Tone.Stiffener, Ink(bad, Part.Secondary));
        v.Part = "plate:header";
        v.Rect(-g.Bp / 2, low, g.Bp / 2, top, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        foreach (int k in new[] { -1, 1 }) v.Line(k * s.Tw / 2, low, k * s.Tw / 2, top, Stroke.Hidden);   // web behind the plate
        v.Part = "plate:doubler";
        if (g.WebDoublerThickness > 0) v.Line(-s.Tw / 2 - g.WebDoublerThickness, low, -s.Tw / 2 - g.WebDoublerThickness, top, Stroke.Hidden);
        v.Part = "bolts:header";
        foreach (double z in Rows(g))
            foreach (int k in new[] { -1, 1 })
            {
                double y = k * g.P3 / 2, r = g.Bolt.D0;
                v.Add(new Circle(new Pt(y, z), r / 2, Tone.None, Ink(bad, Part.Bolts)));
                v.Add(new Circle(new Pt(y, z), g.Bolt.D / 2, Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts)));
                v.Line(y - r, z, y + r, z, Stroke.Centre);
                v.Line(y, z - r, y, z + r, Stroke.Centre);
            }

        double first = Rows(g).First(), last = Rows(g).Last(), x = -side - 1.5 * t;
        v.Part = "plate:header";
        if (g.PlateTopFromBeamTop > 0) v.DimV(top, 0, x, -side, $"{g.PlateTopFromBeamTop:0.#}");
        v.Part = "bolts:header";
        v.DimV(first, top, x, -side, $"{g.E1:0.#}");
        if (g.Rows > 1) v.DimV(last, first, x, -side, g.Rows > 2 ? $"{g.Rows - 1}×{g.P1:0.#}" : $"{g.P1:0.#}");
        v.DimV(low, last, x, -side, $"{g.E1:0.#}");
        v.Part = "plate:header";
        v.DimV(low, top, x - 2.5 * t, -side, $"{g.Hp:0.#}");
        v.Part = "bolts:header";
        v.DimH(-g.P3 / 2, g.P3 / 2, -s.H - 2 * t, -s.H, $"p3 = {g.P3:0.#}");
        v.Part = "plate:header";
        v.DimH(-g.Bp / 2, g.Bp / 2, -s.H - 4.5 * t, -s.H - 2 * t, $"{g.Bp:0.#}");
        v.Part = "bolts:header";
        v.Leader(g.P3 / 2, first, side + 1.5 * t, first, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.Bolts));
        v.Part = "plate:header";
        v.Leader(g.Bp / 2 - 4, low + 6, side + 1.5 * t, low + 6, $"{g.Hp:0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(Part.Plate));
        v.Part = null;
        return v.Build("Header plate, seen from the other beam");
    }

    private static View Plan(HeaderPlateDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        var (_, past, far) = Lengths(g);
        double t = v.Text, half = Math.Max(g.Bp, s.B) / 2 + 20, mid = -p.Tw / 2, web = s.Tw / 2, td = g.WebDoublerThickness, db = g.Bolt.D;

        v.Rect(-p.Tw, -half, 0, half, Tone.Column, Ink(bad, Part.Primary));
        foreach (int k in new[] { -1, 1 }) v.Line(mid + k * p.B / 2, -half, mid + k * p.B / 2, half, Stroke.Hidden);   // flange edges
        EndingBeamFromAboveOn(v, d, far);

        double left = mid - p.B / 2, tx = far + 1.5 * t;
        v.Part = "bolts:header";
        v.DimV(-g.P3 / 2, g.P3 / 2, left - 1.5 * t, left, $"p3 = {g.P3:0.#}");
        v.Part = "plate:header";
        v.DimV(-g.Bp / 2, g.Bp / 2, left - 4 * t, left, $"{g.Bp:0.#}");
        v.Part = "plate:header";
        v.DimH(0, g.Tp, -half - 2 * t, -half, $"{g.Tp:0.#}");
        v.Part = null;
        v.Leader(-p.Tw / 2, half - 8, tx, half - 8, $"{p.Name}, tw = {p.Tw:0.#}", bad.HasFlag(Part.Primary));
        v.Part = "bolts:header";
        v.Leader(g.Tp + 0.3 * db, g.P3 / 2, tx, 2 * t, $"{2 * g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.Bolts));
        v.Part = null;
        v.Leader(far - 10, 0, tx, 0, $"{s.Name}, tw = {s.Tw:0.#}", bad.HasFlag(Part.Secondary));
        v.Part = "plate:doubler";
        if (td > 0) v.Leader(past - 10, -web - td / 2, tx, -2 * t, $"web doubler t = {td:0.#}", bad.HasFlag(Part.Secondary));
        v.Part = "stiffener:notch";
        if (g.HasNotchStiffeners) v.Leader(past - 10, -web - g.NotchStiffenerOutstand * 0.7, tx, -4 * t, "notch stiffeners", bad.HasFlag(Part.Secondary));
        return v.Build("Section from above, at the bolts");
    }

    /// <summary>The beam that ends here from above, with its plate and bolts.</summary>
    internal static void EndingBeamFromAboveOn(ViewBuilder v, HeaderPlateDesign d, double far, bool failed = false)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d) | (failed ? Part.Secondary : Part.None));
        var (notch, past, _) = Lengths(g);
        double leg = g.WeldThroat * Math.Sqrt(2), web = s.Tw / 2, td = g.WebDoublerThickness;
        double flange = g.NotchTop > 0 ? notch : g.Tp;
        v.Line(flange, -s.B / 2, flange, s.B / 2, Stroke.Hidden);
        foreach (int k in new[] { -1, 1 })
        {
            v.Line(flange, k * s.B / 2, far, k * s.B / 2, Stroke.Hidden);
            v.Part = "stiffener:notch";
            if (g.HasNotchStiffeners) v.Rect(g.Tp, k * web, past, k * (web + g.NotchStiffenerOutstand), Tone.None, Stroke.Hidden);
            v.Part = null;
        }
        v.Rect(g.Tp, -web, far, web, Tone.Beam, Ink(bad, Part.Secondary));
        v.Part = "plate:doubler";
        if (td > 0) v.Rect(g.Tp, -web - td, past, -web, Tone.Stiffener, Ink(bad, Part.Secondary));
        v.Part = "plate:header";
        v.Rect(0, -g.Bp / 2, g.Tp, g.Bp / 2, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        v.Part = "weld:header";
        foreach (var (y, k) in new[] { (web, 1), (-web - td, -1) })
            v.Poly(Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld), new(g.Tp, y), new(g.Tp + leg, y), new(g.Tp, y + k * leg));
        var (tone, ink, db, w) = (Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts), g.Bolt.D, g.Bolt.Dm / 2);
        v.Part = "bolts:header";
        foreach (int k in new[] { -1, 1 })
        {
            double y = k * g.P3 / 2;
            v.Rect(-p.Tw - 1.1 * db, y - db / 2, g.Tp, y + db / 2, tone, ink);
            v.Rect(-p.Tw - 0.8 * db, y - w, -p.Tw, y + w, tone, ink);
            v.Rect(g.Tp, y - w, g.Tp + 0.65 * db, y + w, tone, ink);
            v.Line(-p.Tw - 1.1 * db - 10, y, g.Tp + 0.65 * db + 10, y, Stroke.Centre);
        }
        v.Part = null;
    }

    /// <summary>The beam that runs on is cut in front of the plate, or it would hide the bolts.</summary>
    public static View Create3D(HeaderPlateDesign d, double yaw = 35, double pitch = 18)
    {
        var (g, p, s) = (d.Geometry, d.Members.Primary, d.Members.Secondary);
        var scene = new Scene3D(yaw, pitch);
        double mid = -p.Tw / 2, lift = g.SecondaryTopDrop, front = -g.Bp / 2 - 8, back = s.B / 2 + 60;

        // Beams stay in their own colour: red would hide the bolts. The flat views show them in red.
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, lift - p.Tf, lift, Tone.Column);
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, lift - p.H, lift - p.H + p.Tf, Tone.Column);
        scene.Box(-p.Tw, 0, front, back, lift - p.H + p.Tf, lift - p.Tf, Tone.Column);
        EndingBeam(scene, d);
        return scene.Build("3D view, front beam cut away (drag to turn)");
    }

    /// <summary>The beam that ends here with its plate and bolts.</summary>
    internal static void EndingBeam(Scene3D scene, HeaderPlateDesign d, double reach = 0)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var (notch, past, far) = Lengths(g, reach);
        double leg = g.WeldThroat * Math.Sqrt(2), web = s.Tw / 2, db = g.Bolt.D, td = g.WebDoublerThickness;
        double top = -g.PlateTopFromBeamTop, low = top - g.Hp;
        double upper = -Math.Max(g.NotchTop, s.Tf), under = -s.H + Math.Max(g.NotchBottom, s.Tf);
        scene.Box(g.Tp, notch, -web, web, under, upper, Tone.Beam);
        scene.Box(notch, far, -web, web, -s.H + s.Tf, -s.Tf, Tone.Beam);
        scene.Box(g.NotchTop > 0 ? notch : g.Tp, far, -s.B / 2, s.B / 2, -s.Tf, 0, Tone.Beam);
        scene.Box(g.NotchBottom > 0 ? notch : g.Tp, far, -s.B / 2, s.B / 2, -s.H, -s.H + s.Tf, Tone.Beam);

        if (td > 0)
        {
            scene.Bias = scene.EyeY < 0 ? 4 : -4;   // lies against the web
            scene.Part = "plate:doubler";
            scene.Box(g.Tp, past, -web - td, -web, Doubler(d).Low, Doubler(d).High, Tone.Stiffener);
            scene.Bias = 0;
        }
        scene.Part = "stiffener:notch";
        foreach (var (z0, z1) in Stiffeners(d))
            foreach (int k in new[] { -1, 1 })
            {
                scene.Bias = k * scene.EyeY > 0 ? 5 : 0;
                scene.Box(g.Tp, past, k < 0 ? -web - g.NotchStiffenerOutstand : web, k < 0 ? -web : web + g.NotchStiffenerOutstand, z0, z1, Tone.Stiffener);
            }
        scene.Bias = 0;
        scene.Part = "plate:header";
        scene.Box(0, g.Tp, -g.Bp / 2, g.Bp / 2, low, top, Fill(bad, Part.Plate, Tone.Plate));
        scene.Bias = 6;
        scene.Part = "weld:header";
        scene.Box(g.Tp, g.Tp + leg, -web - td - leg, -web - td, WeldOf(d).Low, WeldOf(d).High, Fill(bad, Part.Weld, Tone.Weld));
        scene.Box(g.Tp, g.Tp + leg, web, web + leg, WeldOf(d).Low, WeldOf(d).High, Fill(bad, Part.Weld, Tone.Weld));
        var tone = Fill(bad, Part.Bolts, Tone.Bolt);
        scene.Part = "bolts:header";
        foreach (double z in Rows(g))
            foreach (int k in new[] { -1, 1 })
            {
                double y = k * g.P3 / 2;
                scene.Bias = scene.EyeX > 0 ? 8 : -8;
                scene.PrismX(y, z, g.Bolt.Dm / 2, 6, g.Tp, g.Tp + 0.65 * db, tone);
                scene.Bias = -scene.Bias;
                scene.PrismX(y, z, g.Bolt.Dm / 2, 6, -p.Tw - 0.8 * db, -p.Tw, tone);
                scene.PrismX(y, z, db / 2, 10, -p.Tw - 1.1 * db, -p.Tw - 0.8 * db, tone);
            }
        (scene.Bias, scene.Part) = (0, null);
    }

    private static IEnumerable<double> Rows(HeaderPlateGeometry g) => Enumerable.Range(0, g.Rows).Select(i => -g.PlateTopFromBeamTop - g.E1 - i * g.P1);
    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
