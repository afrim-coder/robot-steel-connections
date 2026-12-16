using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.FinPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a fin plate between two beams, to scale in mm. x along the beam that ends here, from the web face
/// of the beam that runs on; y along the beam that runs on; z up from the top of the beam that ends here.
/// </summary>
public static class FinPlateViews
{
    [Flags]
    private enum Part { None = 0, Plate = 1, Bolts = 2, Weld = 4, Primary = 8, Secondary = 16 }

    /// <summary>Which parts to draw in red for a failing check.</summary>
    private static readonly (string Prefix, Part Part)[] Map =
    {
        ("Detailing: plate e", Part.Plate | Part.Bolts), ("Detailing: plate clears", Part.Plate), ("Detailing: secondary clear", Part.Secondary), ("Detailing: ductility", Part.Plate),
        ("Detailing: notch", Part.Secondary), ("Detailing: top notch", Part.Secondary), ("Detailing: bottom notch", Part.Secondary), ("Detailing: ", Part.Bolts),
        ("Bolt group", Part.Bolts), ("Bearing, fin plate", Part.Plate), ("Bearing, secondary", Part.Secondary),
        ("Fin plate to primary", Part.Weld), ("Extended plate", Part.Weld), ("Fin plate", Part.Plate), ("Secondary", Part.Secondary), ("Primary", Part.Primary),
    };
    private static Part Failing(FinPlateDesign d) => FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Outcome.Governing)).Where(c => !c.Passes)
        .Aggregate(Part.None, (all, c) => all | Map.Where(m => c.Name.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault());

    /// <summary>Where the beam that ends here starts.</summary>
    private static double End(FinPlateGeometry g) => g.PrimaryOutstand + g.Gap;
    private static double Shown(FinPlateGeometry g) => Math.Max(g.PlateWidth, End(g) + g.NotchLength) + 80;

    public static IReadOnlyList<View> All(FinPlateDesign d) => new[] { Elevation(d), Plan(d) };

    private static View Elevation(FinPlateDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double far = Shown(g), t = v.Text, leg = g.WeldThroat * Math.Sqrt(2), mid = -p.Tw / 2, top = -g.PlateTopFromBeamTop, low = top - g.Hp, end = End(g);

        // The beam that runs on, cut through
        double lift = g.SecondaryTopDrop;
        v.Rect(mid - p.B / 2, lift - p.Tf, mid + p.B / 2, lift, Tone.Column, Ink(bad, Part.Primary));
        v.Rect(mid - p.B / 2, lift - p.H, mid + p.B / 2, lift - p.H + p.Tf, Tone.Column, Ink(bad, Part.Primary));
        v.Rect(-p.Tw, lift - p.H + p.Tf, 0, lift - p.Tf, Tone.Column, Ink(bad, Part.Primary));

        // The beam that ends here, with its notches
        double upper = -g.NotchTop, under = -s.H + g.NotchBottom, notch = end + g.NotchLength;
        var outline = new List<Pt> { new(end, under), new(end, upper) };
        if (g.NotchTop > 0) { outline.Add(new(notch, upper)); outline.Add(new(notch, 0)); }
        outline.Add(new(far, 0)); outline.Add(new(far, -s.H));
        if (g.NotchBottom > 0) { outline.Add(new(notch, -s.H)); outline.Add(new(notch, under)); }
        v.Poly(Tone.Beam, Ink(bad, Part.Secondary), outline.ToArray());
        v.Line(g.NotchTop > s.Tf ? notch : end, -s.Tf, far, -s.Tf, Ink(bad, Part.Secondary));
        v.Line(g.NotchBottom > s.Tf ? notch : end, -s.H + s.Tf, far, -s.H + s.Tf, Ink(bad, Part.Secondary));

        // An extended plate fills the space between the flanges and goes on past their tips.
        double o = g.PrimaryOutstand, high = -p.Tf, deep = -p.H + p.Tf;
        v.Part = "plate:fin";
        v.Poly(Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate), g.Extended
            ? new Pt[] { new(0, deep), new(o, deep), new(o, low), new(g.PlateWidth, low), new(g.PlateWidth, top), new(o, top), new(o, high), new(0, high) }
            : new Pt[] { new(0, low), new(g.PlateWidth, low), new(g.PlateWidth, top), new(0, top) });
        v.Line(end, Math.Max(low, under), end, Math.Min(top, upper), Stroke.Hidden);   // beam end behind the plate
        v.Part = "weld:fin";
        v.Rect(0, g.Extended ? deep : low, leg, g.Extended ? high : top, Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        if (g.Extended)
            foreach (double z in new[] { high - leg, deep }) v.Rect(leg, z, o, z + leg, Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        v.Part = "bolts:fin";
        foreach (double z in Bolts(g))
        {
            double r = g.Bolt.D0;
            v.Add(new Circle(new Pt(g.Z, z), g.Bolt.Dm / 2, Tone.None, Ink(bad, Part.Bolts)));
            v.Add(new Circle(new Pt(g.Z, z), g.Bolt.D / 2, Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts)));
            v.Line(g.Z - r, z, g.Z + r, z, Stroke.Centre);
            v.Line(g.Z, z - r, g.Z, z + r, Stroke.Centre);
        }

        double left = mid - p.B / 2, bottom = Math.Min(lift - p.H, -s.H), first = Bolts(g).First(), last = Bolts(g).Last();
        v.Part = "bolts:fin";
        v.DimV(first, 0, left - 1.5 * t, left, $"{g.FirstBoltFromTop:0.#}");
        if (g.Rows > 1) v.DimV(last, first, left - 1.5 * t, left, g.Rows > 2 ? $"{g.Rows - 1}×{g.P1:0.#}" : $"{g.P1:0.#}");
        v.Part = "plate:fin";
        v.DimV(low, top, left - 4 * t, left, $"{g.Hp:0.#}");
        v.Part = "bolts:fin";
        v.DimH(0, g.Z, bottom - 2 * t, bottom, $"{g.Z:0.#}");
        v.Part = "plate:fin";
        v.DimH(g.Z, g.PlateWidth, bottom - 2 * t, bottom, $"{g.E2Plate:0.#}");
        v.Part = g.NotchTop > 0 ? "cut:top" : "cut:bottom";
        if (g.NotchTop > 0 || g.NotchBottom > 0) v.DimH(end, notch, lift + 1.5 * t, lift, $"{g.NotchLength:0.#}");
        v.Part = null;
        if (lift > 0) v.DimV(0, lift, left - 4 * t, left, $"{lift:0.#}");
        v.Part = "cut:top";
        if (g.NotchTop > 0) v.DimV(upper, 0, far + 1.5 * t, far, $"{g.NotchTop:0.#}");
        v.Part = null;
        v.DimV(under, upper, far + 1.5 * t, far, $"{upper - under:0.#}");
        v.Part = "cut:bottom";
        if (g.NotchBottom > 0) v.DimV(-s.H, under, far + 1.5 * t, far, $"{g.NotchBottom:0.#}");

        v.Part = null;
        double tx = far + 3.5 * t, step = 1.8 * t, ty = -t;
        void Note(double x, double z, string text, Part part) { v.Leader(x, z, tx, ty, text, bad.HasFlag(part)); ty -= step; }
        Note(far - 10, -s.Tf / 2, s.Name, Part.Secondary);
        v.Part = "plate:fin";
        Note(g.PlateWidth - 4, top - 6, $"{g.Hp:0.#}×{g.PlateWidth:0.#}×{g.Tp:0.#} {g.PlateSteel}", Part.Plate);
        v.Part = "bolts:fin";
        Note(g.Z, first, $"{g.Rows} × {g.Bolt} {g.BoltGrade}", Part.Bolts);
        v.Part = "weld:fin";
        Note(leg / 2, (top + low) / 2, $"a = {g.WeldThroat:0.#} both sides", Part.Weld);
        v.Part = null;
        ty = Math.Min(ty, lift - p.H + p.Tf / 2);
        Note(mid + p.B / 2 - 6, lift - p.H + p.Tf / 2, p.Name, Part.Primary);
        return v.Build("Side view of the beam that ends here");
    }

    private static View Plan(FinPlateDesign d)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var v = new ViewBuilder();
        double far = Shown(g), t = v.Text, leg = g.WeldThroat * Math.Sqrt(2), mid = -p.Tw / 2, half = s.B / 2 + 25, web = s.Tw / 2, plate = -web - g.Tp, end = End(g);

        v.Rect(-p.Tw, -half, 0, half, Tone.Column, Ink(bad, Part.Primary));
        foreach (int k in new[] { -1, 1 }) v.Line(mid + k * p.B / 2, -half, mid + k * p.B / 2, half, Stroke.Hidden);   // flange edges
        double flange = g.NotchTop > 0 ? end + g.NotchLength : end;
        foreach (int k in new[] { -1, 1 }) v.Line(flange, k * s.B / 2, far, k * s.B / 2, Stroke.Hidden);
        v.Line(flange, -s.B / 2, flange, s.B / 2, Stroke.Hidden);
        v.Rect(end, -web, far, web, Tone.Beam, Ink(bad, Part.Secondary));
        v.Part = "plate:fin";
        v.Rect(0, plate, g.PlateWidth, -web, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        v.Part = "weld:fin";
        foreach (var (y, k) in new[] { (-web, 1), (plate, -1) })
            v.Poly(Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld), new(0, y), new(leg, y), new(0, y + k * leg));
        var (tone, ink, db, w) = (Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts), g.Bolt.D, g.Bolt.Dm / 2);
        v.Part = "bolts:fin";
        v.Rect(g.Z - db / 2, plate - 1.1 * db, g.Z + db / 2, web + 0.65 * db, tone, ink);
        v.Rect(g.Z - w, plate - 0.8 * db, g.Z + w, plate, tone, ink);
        v.Rect(g.Z - w, web, g.Z + w, web + 0.65 * db, tone, ink);
        v.Line(g.Z, plate - 1.1 * db - 10, g.Z, web + 0.65 * db + 10, Stroke.Centre);

        v.Part = null;
        v.DimH(0, end, -half - 2 * t, -half, $"{end:0.#}");
        v.Part = "bolts:fin";
        v.DimH(end, g.Z, -half - 2 * t, -half, $"{g.E2Beam:0.#}");
        v.Part = "plate:fin";
        v.DimH(g.Z, g.PlateWidth, -half - 2 * t, -half, $"{g.E2Plate:0.#}");
        double tx = far + 1.5 * t;
        v.Part = null;
        v.Leader(far - 10, 0, tx, 0, $"{s.Name}, tw = {s.Tw:0.#}", bad.HasFlag(Part.Secondary));
        v.Part = "plate:fin";
        v.Leader(g.PlateWidth - 6, plate + g.Tp / 2, tx, -2 * t, $"t = {g.Tp:0.#} {g.PlateSteel}", bad.HasFlag(Part.Plate));
        v.Part = "bolts:fin";
        v.Leader(g.Z, plate - 0.4 * db, tx, -4 * t, $"{g.Rows} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.Bolts));
        v.Part = null;
        v.Leader(-p.Tw / 2, half - 12, tx, half - 12, $"{p.Name}, tw = {p.Tw:0.#}", bad.HasFlag(Part.Primary));
        return v.Build("Section from above, at the bolts");
    }

    /// <summary>The beam that runs on is cut in front of the bolts, or it would hide them.</summary>
    public static View Create3D(FinPlateDesign d, double yaw = 35, double pitch = 18)
    {
        var (g, p, s, bad) = (d.Geometry, d.Members.Primary, d.Members.Secondary, Failing(d));
        var scene = new Scene3D(yaw, pitch);
        double far = Shown(g) + 60, leg = g.WeldThroat * Math.Sqrt(2), mid = -p.Tw / 2, web = s.Tw / 2, plate = -web - g.Tp, db = g.Bolt.D;
        double top = -g.PlateTopFromBeamTop, low = top - g.Hp, front = plate - 1.1 * db - 8, back = s.B / 2 + 60, end = End(g);

        double drop = g.SecondaryTopDrop;
        // Beams stay in their own colour: red would hide the bolts. The flat views show them in red.
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, drop - p.Tf, drop, Tone.Column);
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, drop - p.H, drop - p.H + p.Tf, Tone.Column);
        scene.Box(-p.Tw, 0, front, back, drop - p.H + p.Tf, drop - p.Tf, Tone.Column);
        double notch = end + g.NotchLength, upper = -Math.Max(g.NotchTop, s.Tf), under = -s.H + Math.Max(g.NotchBottom, s.Tf);
        scene.Box(end, notch, -web, web, under, upper, Tone.Beam);
        scene.Box(notch, far, -web, web, -s.H + s.Tf, -s.Tf, Tone.Beam);
        scene.Box(g.NotchTop > 0 ? notch : end, far, -s.B / 2, s.B / 2, -s.Tf, 0, Tone.Beam);
        scene.Box(g.NotchBottom > 0 ? notch : end, far, -s.B / 2, s.B / 2, -s.H, -s.H + s.Tf, Tone.Beam);

        scene.Bias = scene.EyeY < 0 ? 6 : -6;   // the plate lies against the web
        scene.Part = "plate:fin";
        scene.Box(g.PrimaryOutstand, g.PlateWidth, plate, -web, low, top, Fill(bad, Part.Plate, Tone.Plate));
        if (g.Extended) scene.Box(0, g.PrimaryOutstand, plate, -web, -p.H + p.Tf, -p.Tf, Fill(bad, Part.Plate, Tone.Plate));
        scene.Bias = scene.EyeY < 0 ? 10 : 0;
        scene.Part = "weld:fin";
        scene.Box(0, leg, plate - leg, plate, g.Extended ? -p.H + p.Tf : low, g.Extended ? -p.Tf : top, Fill(bad, Part.Weld, Tone.Weld));
        var tone = Fill(bad, Part.Bolts, Tone.Bolt);
        scene.Part = "bolts:fin";
        foreach (double z in Bolts(g))
        {
            scene.Bias = scene.EyeY < 0 ? 10 : -10;
            scene.PrismY(g.Z, z, g.Bolt.Dm / 2, 6, plate - 0.8 * db, plate, tone);
            scene.PrismY(g.Z, z, db / 2, 10, plate - 1.1 * db, plate - 0.8 * db, tone);
            scene.Bias = scene.EyeY < 0 ? -10 : 10;
            scene.PrismY(g.Z, z, g.Bolt.Dm / 2, 6, web, web + 0.65 * db, tone);
        }
        return scene.Build("3D view, front beam cut away (drag to turn)");
    }

    private static IEnumerable<double> Bolts(FinPlateGeometry g) => Enumerable.Range(0, g.Rows).Select(i => -g.FirstBoltFromTop - i * g.P1);
    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
