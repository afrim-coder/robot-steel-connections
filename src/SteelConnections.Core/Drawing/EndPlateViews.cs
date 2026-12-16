using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.EndPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a moment end plate, to scale in mm. x along the beam from the face of the column flange,
/// y across the beam, z up from the top of the beam.
/// </summary>
internal static class EndPlateViews
{
    [Flags]
    private enum Part { None = 0, Plate = 1, Bolts = 2, Weld = 4, Column = 8, Beam = 16 }

    /// <summary>Which parts to draw in red for a failing check.</summary>
    private static readonly (string Prefix, Part Part)[] Map =
    {
        ("Detailing: plate", Part.Plate), ("Detailing: column", Part.Column | Part.Bolts), ("Detailing: top end", Part.Plate | Part.Bolts), ("Detailing: bottom end", Part.Plate | Part.Bolts), ("Detailing: ", Part.Bolts),
        ("Shear on the bolts", Part.Bolts), ("Tension flange", Part.Weld), ("Web to end plate", Part.Weld),
    };

    /// <summary>The moment check fails on what limits the rows.</summary>
    private static Part Limits(string why) => why.StartsWith("column", StringComparison.Ordinal) ? Part.Column : why.StartsWith("beam", StringComparison.Ordinal) ? Part.Beam : Part.Plate | Part.Bolts;

    private static Part Failing(EndPlateResult r) => FailedParts.Fit(r.Detailing).Concat(FailedParts.Strength(r.Governing)).Where(c => !c.Passes).Aggregate(Part.None, (all, c) => all
        | (c.Name.StartsWith("Joint moment", StringComparison.Ordinal) || c.Name.StartsWith("Moment and axial", StringComparison.Ordinal) ? r.LimitedBy.Select(Limits).Aggregate(Part.None, (a, b) => a | b)
            : Map.Where(m => c.Name.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault()));

    public static IReadOnlyList<View> All(EndPlateResult r) => new[] { Elevation(r), Front(r), Plan(r) };

    private static double Far(EndPlateGeometry g, double h) => g.Tp + Math.Max(120, 0.7 * h);
    private static double Out(EndPlateGeometry g) => Math.Max(g.ExtTop, g.ExtBottom) + 70;   // column drawn past the plate

    private static View Elevation(EndPlateResult r)
    {
        var (g, b, c, bad) = (r.Design.Geometry, r.Design.Members.Beam, r.Design.Members.Column, Failing(r));
        var v = new ViewBuilder();
        double t = v.Text, far = Far(g, b.H), up = Out(g), down = -b.H - up;

        v.Rect(-c.H, down, 0, up, Tone.Column, Ink(bad, Part.Column));
        foreach (double x in new[] { -c.H + c.Tf, -c.Tf }) v.Line(x, down, x, up, Ink(bad, Part.Column));
        if (r.BothSides) { v.Flip = -c.H; BeamSide(v, r, bad, far); v.Flip = null; }
        BeamSide(v, r, bad, far);

        var rows = g.RowsFromBeamTop.Select(x => -x).ToList();
        double dim = far + 1.5 * t;
        v.Part = "bolts:end";
        var stops = new[] { g.ExtTop }.Concat(rows).Concat(new[] { -b.H - g.ExtBottom }).ToList();
        for (int i = 1; i < stops.Count; i++) v.DimV(stops[i], stops[i - 1], dim, far, $"{stops[i - 1] - stops[i]:0.#}");
        v.Part = null;
        v.DimV(-b.H, 0, dim + 2.5 * t, far, $"{b.H:0.#}");

        double tx = dim + 5 * t, ty = 1.8 * t;
        void Note(double x, double z, string text, Part part) { v.Leader(x, z, tx, ty, text, bad.HasFlag(part)); ty -= 1.8 * t; }
        v.Part = "plate:end";
        Note(g.Tp / 2, g.ExtTop - 4, $"plate t = {g.Tp:0.#}, {g.PlateSteel}", Part.Plate);
        v.Part = "weld:end";
        Note(g.Tp + g.FlangeWeldThroat * 0.5, 2, $"flange welds a = {g.FlangeWeldThroat:0.#}", Part.Weld);
        v.Part = null;
        Note(far - 10, -b.Tf / 2, b.Name, Part.Beam);
        v.Part = "weld:end";
        Note(g.Tp + g.WebWeldThroat * 0.7, -b.H / 2, $"web welds a = {g.WebWeldThroat:0.#}", Part.Weld);
        v.Part = null;
        ty = Math.Min(ty, -b.H - g.ExtBottom);
        Note(-c.Tf / 2, down + 12, c.Name, Part.Column);
        return v.Build("Side view");
    }

    private static void BeamSide(ViewBuilder v, EndPlateResult r, Part bad, double far)
    {
        var (g, b, c) = (r.Design.Geometry, r.Design.Members.Beam, r.Design.Members.Column);
        double af = g.FlangeWeldThroat * Math.Sqrt(2), aw = g.WebWeldThroat * Math.Sqrt(2), tp = g.Tp;
        v.Rect(tp, -b.H, far, 0, Tone.Beam, Ink(bad, Part.Beam));
        v.Line(tp, -b.Tf, far, -b.Tf, Ink(bad, Part.Beam)); v.Line(tp, -b.H + b.Tf, far, -b.H + b.Tf, Ink(bad, Part.Beam));
        v.Part = "plate:end";
        v.Rect(0, -b.H - g.ExtBottom, tp, g.ExtTop, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        v.Part = "weld:end";
        var (weld, edge) = (Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        v.Rect(tp, -b.H + b.Tf + af, tp + aw, -b.Tf - af, weld, edge);
        foreach (var (z, way) in new[] { (0.0, 1), (-b.Tf, -1), (-b.H + b.Tf, 1), (-b.H, -1) })
            v.Poly(weld, edge, new(tp, z), new(tp + af, z), new(tp, z + way * af));
        v.Part = "bolts:end";
        foreach (double z in g.RowsFromBeamTop.Select(x => -x)) Bolt(v, g, c.Tf, z, bad);
        v.Part = null;
    }

    /// <summary>A bolt along x through the plate and the column flange.</summary>
    private static void Bolt(ViewBuilder v, EndPlateGeometry g, double tfc, double at, Part bad)
    {
        var (tone, ink, d, w) = (Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts), g.Bolt.D, g.Bolt.Dm / 2);
        v.Rect(-tfc - 1.1 * d, at - d / 2, g.Tp, at + d / 2, tone, ink);
        v.Rect(-tfc - 0.8 * d, at - w, -tfc, at + w, tone, ink);
        v.Rect(g.Tp, at - w, g.Tp + 0.65 * d, at + w, tone, ink);
        v.Line(-tfc - 1.1 * d - 10, at, g.Tp + 0.65 * d + 10, at, Stroke.Centre);
    }

    private static View Front(EndPlateResult r)
    {
        var (g, b, c, bad) = (r.Design.Geometry, r.Design.Members.Beam, r.Design.Members.Column, Failing(r));
        var v = new ViewBuilder();
        double t = v.Text, top = g.ExtTop, low = -b.H - g.ExtBottom, side = Math.Max(g.Bp, Math.Max(b.B, c.B)) / 2;
        v.Part = "plate:end";
        v.Rect(-g.Bp / 2, low, g.Bp / 2, top, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
        v.Part = null;
        foreach (int k in new[] { -1, 1 })
        {
            v.Line(k * c.B / 2, low - 25, k * c.B / 2, top + 25, Stroke.Hidden);   // column flange behind the plate
            v.Line(k * c.Tw / 2, low - 25, k * c.Tw / 2, top + 25, Stroke.Hidden);
        }
        foreach (var (z0, z1) in new[] { (-b.Tf, 0.0), (-b.H, -b.H + b.Tf) }) v.Rect(-b.B / 2, z0, b.B / 2, z1, Tone.Beam, Ink(bad, Part.Beam));
        v.Rect(-b.Tw / 2, -b.H + b.Tf, b.Tw / 2, -b.Tf, Tone.Beam, Ink(bad, Part.Beam));
        v.Part = "bolts:end";
        foreach (double z in g.RowsFromBeamTop.Select(x => -x))
            foreach (int k in new[] { -1, 1 })
            {
                double y = k * g.W / 2, d = g.Bolt.D0;
                v.Add(new Circle(new Pt(y, z), g.Bolt.Dm / 2, Tone.None, Ink(bad, Part.Bolts)));
                v.Add(new Circle(new Pt(y, z), g.Bolt.D / 2, Fill(bad, Part.Bolts, Tone.Bolt), Ink(bad, Part.Bolts)));
                v.Line(y - d, z, y + d, z, Stroke.Centre); v.Line(y, z - d, y, z + d, Stroke.Centre);
            }
        double x = -side - 1.5 * t, under = low - 25;
        v.Part = "plate:end";
        if (g.ExtTop > 0) v.DimV(0, top, x, -side, $"{g.ExtTop:0.#}");
        v.Part = null;
        v.DimV(-b.H, 0, x, -side, $"{b.H:0.#}");
        v.Part = "plate:end";
        if (g.ExtBottom > 0) v.DimV(low, -b.H, x, -side, $"{g.ExtBottom:0.#}");
        v.DimV(low, top, x - 2.5 * t, -side, $"{g.Hp(b.H):0.#}");
        v.Part = "bolts:end";
        v.DimH(-g.W / 2, g.W / 2, under - 2 * t, under, $"w = {g.W:0.#}");
        v.Part = "plate:end";
        v.DimH(-g.Bp / 2, g.Bp / 2, under - 4.5 * t, under - 2 * t, $"{g.Bp:0.#}");
        double first = -g.RowsFromBeamTop.Min();
        v.Part = "bolts:end";
        v.Leader(g.W / 2, first, side + 1.5 * t, first, $"{2 * g.RowsFromBeamTop.Count} × {g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.Bolts));
        v.Part = "plate:end";
        v.Leader(g.Bp / 2 - 4, low + 6, side + 1.5 * t, low + 6, $"{g.Hp(b.H):0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(Part.Plate));
        v.Part = null;
        v.Leader(c.B / 2, low - 18, side + 1.5 * t, low - 18, $"column flange {c.B:0.#}×{c.Tf:0.#}", bad.HasFlag(Part.Column));
        return v.Build("End plate, seen from the beam");
    }

    private static View Plan(EndPlateResult r)
    {
        var (g, b, c, bad) = (r.Design.Geometry, r.Design.Members.Beam, r.Design.Members.Column, Failing(r));
        var v = new ViewBuilder();
        double t = v.Text, far = Far(g, 0.6 * b.H), half = Math.Max(g.Bp, Math.Max(b.B, c.B)) / 2;
        foreach (var (x0, x1) in new[] { (-c.Tf, 0.0), (-c.H, -c.H + c.Tf) }) v.Rect(x0, -c.B / 2, x1, c.B / 2, Tone.Column, Ink(bad, Part.Column));
        v.Rect(-c.H + c.Tf, -c.Tw / 2, -c.Tf, c.Tw / 2, Tone.Column, Ink(bad, Part.Column));
        void Side()
        {
            foreach (int k in new[] { -1, 1 }) v.Line(g.Tp, k * b.B / 2, far, k * b.B / 2, Stroke.Hidden);   // flange above the section
            v.Rect(g.Tp, -b.Tw / 2, far, b.Tw / 2, Tone.Beam, Ink(bad, Part.Beam));
            v.Part = "plate:end";
            v.Rect(0, -g.Bp / 2, g.Tp, g.Bp / 2, Fill(bad, Part.Plate, Tone.Plate), Ink(bad, Part.Plate));
            v.Part = "weld:end";
            double leg = g.WebWeldThroat * Math.Sqrt(2);
            foreach (int k in new[] { -1, 1 })
            {
                v.Part = "weld:end";
                v.Poly(Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld), new(g.Tp, k * b.Tw / 2), new(g.Tp + leg, k * b.Tw / 2), new(g.Tp, k * (b.Tw / 2 + leg)));
                v.Part = "bolts:end";
                Bolt(v, g, c.Tf, k * g.W / 2, bad);
            }
            v.Part = null;
        }
        if (r.BothSides) { v.Flip = -c.H; Side(); v.Flip = null; }
        Side();
        double tx = far + 1.5 * t;
        v.Part = null;
        v.DimH(-c.H, 0, -half - 2 * t, -half, $"{c.H:0.#}");
        v.Part = "plate:end";
        v.DimH(0, g.Tp, -half - 2 * t, -half, $"{g.Tp:0.#}");
        v.Part = "bolts:end";
        v.DimV(-g.W / 2, g.W / 2, tx, far, $"w = {g.W:0.#}");
        v.Part = null;
        v.Leader(-c.Tf / 2, c.B / 2 - 6, tx, half + 2.5 * t, $"{c.Name}, tf = {c.Tf:0.#}, tw = {c.Tw:0.#}", bad.HasFlag(Part.Column));
        v.Part = "bolts:end";
        v.Leader(g.Tp + 0.3 * g.Bolt.D, g.W / 2, tx, half + 0.5 * t, $"{g.Bolt} {g.BoltGrade}", bad.HasFlag(Part.Bolts));
        v.Part = null;
        v.Leader(far - 10, 0, tx + 1.5 * t, 0, $"{b.Name}, tw = {b.Tw:0.#}", bad.HasFlag(Part.Beam));
        return v.Build("Section from above, at the bolts");
    }

    public static View Create3D(EndPlateResult r, double yaw, double pitch)
    {
        var (g, b, c, bad) = (r.Design.Geometry, r.Design.Members.Beam, r.Design.Members.Column, Failing(r));
        var scene = new Scene3D(yaw, pitch);
        double up = Out(g), down = -b.H - up, far = Far(g, b.H);
        // Members stay in their own colour: red would hide the bolts. The flat views show them in red.
        foreach (var (x0, x1) in new[] { (-c.Tf, 0.0), (-c.H, -c.H + c.Tf) }) scene.Box(x0, x1, -c.B / 2, c.B / 2, down, up, Tone.Column);
        scene.Box(-c.H + c.Tf, -c.Tf, -c.Tw / 2, c.Tw / 2, down, up, Tone.Column);
        Side();
        if (r.BothSides) { scene.Frame = (180, -c.H, 0, 0); Side(); }
        return scene.Build();

        void Side()
        {
            double af = g.FlangeWeldThroat * Math.Sqrt(2), aw = g.WebWeldThroat * Math.Sqrt(2), tp = g.Tp, d = g.Bolt.D;
            scene.Box(tp, far, -b.Tw / 2, b.Tw / 2, -b.H + b.Tf, -b.Tf, Tone.Beam);
            scene.Box(tp, far, -b.B / 2, b.B / 2, -b.Tf, 0, Tone.Beam);
            scene.Box(tp, far, -b.B / 2, b.B / 2, -b.H, -b.H + b.Tf, Tone.Beam);
            scene.Part = "plate:end";
            scene.Box(0, tp, -g.Bp / 2, g.Bp / 2, -b.H - g.ExtBottom, g.ExtTop, Fill(bad, Part.Plate, Tone.Plate));
            scene.Part = "weld:end";
            var weld = Fill(bad, Part.Weld, Tone.Weld);
            scene.Bias = 6;
            scene.Box(tp, tp + af, -b.B / 2, b.B / 2, 0, af, weld);
            scene.Box(tp, tp + af, -b.B / 2, b.B / 2, -b.H - af, -b.H, weld);
            foreach (int k in new[] { -1, 1 })
                scene.Box(tp, tp + aw, Math.Min(k * b.Tw / 2, k * (b.Tw / 2 + aw)), Math.Max(k * b.Tw / 2, k * (b.Tw / 2 + aw)), -b.H + b.Tf + af, -b.Tf - af, weld);
            scene.Part = "bolts:end";
            var tone = Fill(bad, Part.Bolts, Tone.Bolt);
            foreach (double z in g.RowsFromBeamTop.Select(x => -x))
                foreach (int k in new[] { -1, 1 })
                {
                    double y = k * g.W / 2;
                    scene.Bias = scene.EyeX > 0 ? 8 : -8;
                    scene.PrismX(y, z, g.Bolt.Dm / 2, 6, tp, tp + 0.65 * d, tone);
                    scene.Bias = -scene.Bias;
                    scene.PrismX(y, z, g.Bolt.Dm / 2, 6, -c.Tf - 0.8 * d, -c.Tf, tone);
                    scene.PrismX(y, z, d / 2, 10, -c.Tf - 1.1 * d, -c.Tf - 0.8 * d, tone);
                }
            (scene.Bias, scene.Part) = (0, null);
        }
    }

    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
