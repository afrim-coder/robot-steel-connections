using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a cap plate connection, to scale in mm. x along the beam, y across it, z up;
/// z = 0 is the top of the cap plate (underside of the beam).
/// </summary>
public static class CapPlateViews
{
    internal const double ColumnShown = 120;

    /// <param name="above">The column stands on the beam: the same drawing upside down.</param>
    public static IReadOnlyList<View> All(CapPlateDesign d, bool above = false) => new[]
    {
        Plan(d, above ? "Plan of the plate on top of the beam" : "Plan of cap plate (beam above shown as lines)"),
        Elevation(d, above), Section(d, above),
    };

    /// <summary>A column below and one above the beam.</summary>
    public static IReadOnlyList<View> Stacked(CapPlateDesign below, CapPlateDesign above)
    {
        ViewBuilder side = new(), section = new();
        var bad = CapPlateParts.Failing(below) | CapPlateParts.Failing(above);
        double half = Math.Max(Half(below), Half(above)), top = above.Geometry.Tp + ColumnShown;
        BeamSide(side, below, half, bad, top);
        BeamSection(section, below, bad);
        foreach (var d in new[] { below, above })
        {
            side.Mirror = section.Mirror = d == below ? null : below.Members.Beam.H;
            ColumnSide(side, d, half, d == below ? "cap" : "top");
            ColumnSection(section, d, role: d == below ? "cap" : "top");
        }
        return new[] { side.Build("Side view, along the beam"), section.Build("Section across the beam"), Plan(below, "Plan of the plate below the beam"), Plan(above, "Plan of the plate on top of the beam", "top") };
    }

    internal static double Half(CapPlateDesign d) => Along(d.Geometry.Lp, d.Geometry.Bp, d.Geometry) / 2 + 60;

    /// <summary>Width, seen square to the beam, of a rectangle that is square to the column. For the width across the beam swap the sizes.</summary>
    internal static double Along(double length, double width, CapPlateGeometry g)
    {
        double a = Math.Abs(g.SkewDeg) * Math.PI / 180;
        return length * Math.Cos(a) + width * Math.Sin(a);
    }
    /// <summary>Where the nearest corner of that rectangle is. Side view: seen from −y. Section: seen from +x.</summary>
    private static double CornerAt(double length, double width, CapPlateGeometry g, bool section)
    {
        double a = -g.SkewDeg * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        var corners = from i in new[] { -1, 1 } from j in new[] { -1, 1 } let x = i * length / 2 let y = j * width / 2 select new Pt(x * cos - y * sin, x * sin + y * cos);
        return section ? corners.OrderByDescending(c => c.X).First().Y : corners.OrderBy(c => c.Y).First().X;
    }

    public static View Plan(CapPlateDesign d, string title = "Plan of cap plate (beam above shown as lines)", string role = "cap")
    {
        var v = new ViewBuilder();
        PlanOn(v, d, role);
        return v.Build(title);
    }

    internal static void PlanOn(ViewBuilder v, CapPlateDesign d, string role = "cap")
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        double lx = g.Lp / 2, ly = g.Bp / 2, ext = lx + 25, t = v.Text, from = -(g.BeamEndDistance ?? ext);

        v.Part = "plate:" + role;
        v.Rect(-lx, -ly, lx, ly, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        // Weld around the column, then the column itself (both under the plate).
        double leg = g.ColumnWeldThroat * Math.Sqrt(2);
        v.Part = "weld:" + role;
        v.Rect(-c.H / 2 - leg, -c.B / 2 - leg, c.H / 2 + leg, c.B / 2 + leg, bad.HasFlag(CapPlatePart.ColumnWeld) ? Tone.Fail : Tone.Weld, Stroke.None);
        v.Part = null;
        v.Rect(-c.H / 2, -c.B / 2, c.H / 2, c.B / 2, Tone.Column, Stroke.Hidden);
        v.Rect(-c.H / 2 + c.T, -c.B / 2 + c.T, c.H / 2 - c.T, c.B / 2 - c.T, Tone.Paper, Stroke.Hidden);
        v.Part = "plate:" + role;
        v.Rect(-c.H / 2 + c.T, -c.B / 2 + c.T, c.H / 2 - c.T, c.B / 2 - c.T, Tone.Plate, Stroke.Hidden);
        v.Part = null;
        // Beam above: flange edges, web, stiffeners.
        v.Turn = g.SkewDeg;
        foreach (int s in new[] { -1, 1 })
        {
            v.Line(from, s * b.B / 2, ext, s * b.B / 2, Ink(bad, CapPlatePart.Beam));
            v.Line(from, s * b.Tw / 2, ext, s * b.Tw / 2, Stroke.Hidden);
            v.Part = "stiffener:web";
            if (g.Stiffeners is { } st)
                v.Rect(-st.Ts / 2, s * b.Tw / 2, st.Ts / 2, s * (b.Tw / 2 + st.Bs), StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners));
            v.Part = null;
        }
        if (g.IsBeamEnd) v.Line(from, -b.B / 2, from, b.B / 2, Ink(bad, CapPlatePart.Beam));
        v.Part = "bolts:" + role;
        foreach (var (x, y) in Bolts(g))
        {
            v.Add(new Circle(new Pt(x, y), g.Bolt.D0 / 2, Tone.None, Ink(bad, CapPlatePart.Bolts)));
            v.Add(new Circle(new Pt(x, y), g.Bolt.D / 2, BoltTone(bad), Ink(bad, CapPlatePart.Bolts)));
            v.Line(x - g.Bolt.D0, y, x + g.Bolt.D0, y, Stroke.Centre);
            v.Line(x, y - g.Bolt.D0, x, y + g.Bolt.D0, Stroke.Centre);
        }

        v.Turn = 0;
        bool skewed = g.SkewDeg != 0;
        double turn = g.SkewDeg * Math.PI / 180, px = g.PAcross / 2, gy = g.GAcross / 2;   // bolts measured square to the plate
        double low = -Math.Max(ly, b.B / 2), left = Math.Min(-ext, from);
        if (skewed) { low = Math.Min(low, -b.B / 2 * Math.Cos(turn) - ext * Math.Sin(Math.Abs(turn))); left -= b.B / 2 * Math.Sin(Math.Abs(turn)); }
        v.Part = "bolts:" + role;
        v.DimH(-lx, -px, low - 2 * t, low, $"{g.E1:0.#}");
        v.DimH(-px, px, low - 2 * t, low, skewed ? $"{g.PAcross:0.#}" : $"p = {g.P:0.#}");
        v.DimH(px, lx, low - 2 * t, low, $"{g.E1:0.#}");
        v.Part = "plate:" + role;
        v.DimH(-lx, lx, low - 4.5 * t, low - 2 * t, $"{g.Lp:0.#}");
        v.Part = "bolts:" + role;
        v.DimV(-ly, -gy, left - 1.5 * t, left, $"{g.E2Plate:0.#}");
        v.DimV(-gy, gy, left - 1.5 * t, left, skewed ? $"{g.GAcross:0.#}" : $"g = {g.G:0.#}");
        v.DimV(gy, ly, left - 1.5 * t, left, $"{g.E2Plate:0.#}");
        v.Part = "plate:" + role;
        v.DimV(-ly, ly, left - 4 * t, left - 1.5 * t, $"{g.Bp:0.#}");
        v.Part = null;

        double tx = ext + 1.5 * t + (skewed ? b.B / 2 * Math.Sin(Math.Abs(turn)) : 0);
        double bx = g.P / 2 * Math.Cos(turn) - g.G / 2 * Math.Sin(turn), by = g.P / 2 * Math.Sin(turn) + g.G / 2 * Math.Cos(turn);
        if (skewed)
        {
            v.Leader(ext * Math.Cos(turn) - b.B / 2 * Math.Sin(turn), ext * Math.Sin(turn) + b.B / 2 * Math.Cos(turn), tx, by + 2 * t, $"beam at {Math.Abs(g.SkewDeg):0.#}°");
            v.Part = "bolts:" + role;
            v.Leader(bx, by, tx, by - 1.5 * t, $"p = {g.P:0.#}, g = {g.G:0.#}");
        }
        v.Part = "bolts:" + role;
        v.Leader(bx, by, tx, by, $"4 × {g.Bolt} {g.BoltGrade}", bad.HasFlag(CapPlatePart.Bolts));
        v.Part = "weld:" + role;
        v.Leader(c.H / 2 + leg / 2, c.B / 4, tx, c.B / 4, $"a = {g.ColumnWeldThroat:0.#} all round", bad.HasFlag(CapPlatePart.ColumnWeld));
        v.Part = "plate:" + role;
        v.Leader(lx - 4, -g.G / 2 + 2 * t, tx, -g.G / 2 + 2 * t, $"t = {g.Tp:0.#} {g.PlateSteel}", bad.HasFlag(CapPlatePart.Plate));
        v.Part = null;
    }

    public static View Elevation(CapPlateDesign d, bool above = false)
    {
        var v = new ViewBuilder { Mirror = above ? d.Members.Beam.H : null };
        BeamSide(v, d, Half(d), CapPlateParts.Failing(d), 0);
        ColumnSide(v, d, Half(d));
        return v.Build("Side view, along the beam");
    }

    public static View Section(CapPlateDesign d, bool above = false)
    {
        var v = new ViewBuilder { Mirror = above ? d.Members.Beam.H : null };
        BeamSection(v, d, CapPlateParts.Failing(d));
        ColumnSection(v, d);
        return v.Build("Section across the beam");
    }

    /// <param name="onTop">Height of what stands on the beam: the dimension of the beam end goes above it.</param>
    internal static void BeamSide(ViewBuilder v, CapPlateDesign d, double half, CapPlatePart bad, double onTop)
    {
        var (g, b) = (d.Geometry, d.Members.Beam);
        double t = v.Text, from = -(g.BeamEndDistance ?? half);
        v.Rect(from, 0, half, b.H, Tone.Beam, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.Tf, half, b.Tf, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.H - b.Tf, half, b.H - b.Tf, Ink(bad, CapPlatePart.Beam));
        if (g.Stiffeners is { } st)
        {
            v.Part = "stiffener:web";
            v.Rect(-st.Ts / 2, b.Tf, st.Ts / 2, b.H - b.Tf, StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners));
            v.Leader(st.Ts / 2, b.H / 2, half + 1.5 * t, b.H / 2, $"2 × {st.Bs:0.#}×{st.Ts:0.#}, a = {g.StiffenerWeldThroat:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
        }
        v.Part = null;
        double left = Math.Min(from, -Along(g.Lp, g.Bp, g) / 2);
        v.DimV(0, b.H, left - 1.5 * t, left, $"{b.Name}");
        if (!g.IsBeamEnd) return;
        v.DimH(from, 0, b.H + onTop + (onTop > 0 ? 4 : 1.5) * t, b.H + onTop, $"{-from:0.#}");
        v.Line(0, -g.Tp - ColumnShown, 0, b.H + onTop + 8, Stroke.Centre);
    }

    /// <summary>Column below the beam with its plate, weld and bolts.</summary>
    internal static void ColumnSide(ViewBuilder v, CapPlateDesign d, double half, string role = "cap")
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        double leg = g.ColumnWeldThroat * Math.Sqrt(2), t = v.Text, tx = half + 1.5 * t;
        bool skewed = g.SkewDeg != 0;
        double ch = Along(c.H, c.B, g), lp = Along(g.Lp, g.Bp, g);
        v.Rect(-ch / 2, -g.Tp - ColumnShown, ch / 2, -g.Tp, Tone.Column);
        if (skewed) { double x = CornerAt(c.H, c.B, g, false); v.Line(x, -g.Tp - ColumnShown, x, -g.Tp, Stroke.Solid); }
        v.Part = "plate:" + role;
        v.Rect(-lp / 2, -g.Tp, lp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        if (skewed)
        {
            double x = CornerAt(c.H, c.B, g, false), px = CornerAt(g.Lp, g.Bp, g, false);
            v.Line(px, -g.Tp, px, 0, Stroke.Solid);
        }
        v.Part = "weld:" + role;
        Welds(v, ch, g.Tp, leg, bad);
        v.Part = "bolts:" + role;
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.P / 2, g, b.Tf, bad);

        v.Part = skewed ? "bolts:" + role : null;
        if (!skewed) v.DimH(-c.H / 2, c.H / 2, -g.Tp - ColumnShown - 1.5 * t, -g.Tp - ColumnShown, $"{c.H:0.#}");
        else v.DimH(-g.P / 2, g.P / 2, -g.Tp - ColumnShown - 1.5 * t, -g.Tp - ColumnShown, $"p = {g.P:0.#}");
        v.Part = "bolts:" + role;
        v.Leader(g.P / 2, b.Tf + g.Bolt.D * 0.4, tx, b.H * 0.25, $"4 × {g.Bolt} {g.BoltGrade}", bad.HasFlag(CapPlatePart.Bolts));
        v.Part = "plate:" + role;
        v.Leader(lp / 2, -g.Tp / 2, tx, -g.Tp / 2 - t, $"{g.Lp:0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(CapPlatePart.Plate));
        v.Part = "weld:" + role;
        v.Leader(ch / 2 + leg / 2, -g.Tp - leg / 2, tx, -g.Tp - 2.8 * t, $"a = {g.ColumnWeldThroat:0.#}", bad.HasFlag(CapPlatePart.ColumnWeld));
        v.Part = null;
        v.Leader(ch / 2 - c.T / 2, -g.Tp - ColumnShown * 0.75, tx, -g.Tp - ColumnShown * 0.75, c.Name + (skewed ? $", at {Math.Abs(g.SkewDeg):0.#}°" : ""));
    }

    private static void BeamSection(ViewBuilder v, CapPlateDesign d, CapPlatePart bad)
    {
        var (g, b) = (d.Geometry, d.Members.Beam);
        double side = Math.Max(Along(g.Bp, g.Lp, g), b.B) / 2, t = v.Text;
        v.Part = "stiffener:web";
        if (g.Stiffeners is { } st)
            foreach (int s in new[] { -1, 1 })
            {
                double y0 = s * b.Tw / 2, y1 = s * (b.Tw / 2 + st.Bs), n = st.Snipe, z0 = b.Tf, z1 = b.H - b.Tf;
                v.Poly(StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners), new(y0 + s * n, z0), new(y1, z0), new(y1, z1), new(y0 + s * n, z1), new(y0, z1 - n), new(y0, z0 + n));
            }
        v.Part = null;
        v.Add(new Polygon(Profile(b), Tone.Beam, Ink(bad, CapPlatePart.Beam)));
        v.DimV(0, b.H, -side - 1.5 * t, -side, $"{b.H:0.#}");
        v.Part = "stiffener:web";
        if (g.Stiffeners is { } s2)
            v.Leader(b.Tw / 2 + s2.Bs * 0.8, b.H * 0.6, side + 1.5 * t, b.H * 0.6, $"{s2.Bs:0.#}×{s2.Ts:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
        v.Part = null;
    }

    internal static void ColumnSection(ViewBuilder v, CapPlateDesign d, bool dimensions = true, string role = "cap")
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        double leg = g.ColumnWeldThroat * Math.Sqrt(2), cb = Along(c.B, c.H, g), bp = Along(g.Bp, g.Lp, g), side = Math.Max(bp, b.B) / 2, t = v.Text;
        // Column cut through its middle: two walls.
        bool skewed = g.SkewDeg != 0;   // then seen from outside, a cut would not be square
        v.Rect(-cb / 2, -g.Tp - ColumnShown, cb / 2, -g.Tp, skewed ? Tone.Column : Tone.None);
        if (!skewed) foreach (int s in new[] { -1, 1 }) v.Rect(s * c.B / 2, -g.Tp - ColumnShown, s * (c.B / 2 - c.T), -g.Tp, Tone.Column);
        if (skewed) { double y = CornerAt(c.H, c.B, g, true); v.Line(y, -g.Tp - ColumnShown, y, -g.Tp, Stroke.Solid); }
        v.Part = "plate:" + role;
        v.Rect(-bp / 2, -g.Tp, bp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        if (skewed)
        {
            double py = CornerAt(g.Lp, g.Bp, g, true);
            v.Line(py, -g.Tp, py, 0, Stroke.Solid);
        }
        v.Part = "weld:" + role;
        Welds(v, cb, g.Tp, leg, bad);
        v.Part = "bolts:" + role;
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.G / 2, g, b.Tf, bad);

        if (!dimensions) { v.Part = null; return; }
        double under = -g.Tp - ColumnShown;
        v.DimH(-g.G / 2, g.G / 2, under - 4 * t, under, $"g = {g.G:0.#}");
        v.Part = null;
        if (!skewed) v.DimH(-c.B / 2, c.B / 2, under - 1.5 * t, under, $"{c.B:0.#}");
        v.Leader(cb / 2 - c.T / 2, -g.Tp - ColumnShown * 0.6, side + 1.5 * t, -g.Tp - ColumnShown * 0.6, $"t = {c.T:0.#}");
        v.Part = "plate:" + role;
        v.DimV(-g.Tp, 0, -side - 4 * t, -side, $"{g.Tp:0.#}");
        v.Part = null;
    }

    // ---- shared parts

    internal static IEnumerable<(double X, double Y)> Bolts(CapPlateGeometry g) =>
        from sx in new[] { -1, 1 } from sy in new[] { -1, 1 } select (sx * g.P / 2, sy * g.G / 2);

    private static Stroke Ink(CapPlatePart bad, CapPlatePart part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone StiffTone(CapPlatePart bad) => bad.HasFlag(CapPlatePart.Stiffeners) ? Tone.Fail : Tone.Stiffener;
    private static Tone BoltTone(CapPlatePart bad) => bad.HasFlag(CapPlatePart.Bolts) ? Tone.Fail : Tone.Bolt;

    /// <summary>Bolt seen from the side: head under the plate, nut on the beam flange.</summary>
    private static void Bolt(ViewBuilder v, double x, CapPlateGeometry g, double tf, CapPlatePart bad)
    {
        double r = g.Bolt.D / 2, w = g.Bolt.Dm / 2, head = 0.65 * g.Bolt.D, nut = 0.8 * g.Bolt.D;
        var (tone, ink) = (BoltTone(bad), Ink(bad, CapPlatePart.Bolts));
        v.Rect(x - r, -g.Tp, x + r, tf + nut + 0.3 * g.Bolt.D, tone, ink);
        v.Rect(x - w, -g.Tp - head, x + w, -g.Tp, tone, ink);
        v.Rect(x - w, tf, x + w, tf + nut, tone, ink);
        v.Line(x, -g.Tp - head - 8, x, tf + nut + 14, Stroke.Centre);
    }

    private static void Welds(ViewBuilder v, double columnWidth, double tp, double leg, CapPlatePart bad)
    {
        var tone = bad.HasFlag(CapPlatePart.ColumnWeld) ? Tone.Fail : Tone.Weld;
        foreach (int s in new[] { -1, 1 })
            v.Poly(tone, Ink(bad, CapPlatePart.ColumnWeld), new(s * columnWidth / 2, -tp), new(s * (columnWidth / 2 + leg), -tp), new(s * columnWidth / 2, -tp - leg));
    }

    /// <summary>I-profile outline with root radii, bottom at z = 0.</summary>
    private static IReadOnlyList<Pt> Profile(Sections.ISection b)
    {
        var right = new List<Pt> { new(b.B / 2, 0), new(b.B / 2, b.Tf) };
        double cx = b.Tw / 2 + b.R;
        for (int i = 0; i <= 6; i++)   // lower root, from flange to web
        {
            double a = Math.PI / 2 * i / 6;
            right.Add(new(cx - b.R * Math.Sin(a), b.Tf + b.R - b.R * Math.Cos(a)));
        }
        right.AddRange(right.AsEnumerable().Reverse().Select(p => new Pt(p.X, b.H - p.Y)).ToList());
        return right.Concat(right.AsEnumerable().Reverse().Select(p => new Pt(-p.X, p.Y))).ToList();
    }
}
