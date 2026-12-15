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
    private const double ColumnShown = 120;

    public static IReadOnlyList<View> All(CapPlateDesign d) => new[] { Plan(d), Elevation(d), Section(d) };

    public static View Plan(CapPlateDesign d)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        var v = new ViewBuilder();
        double lx = g.Lp / 2, ly = g.Bp / 2, ext = lx + 25, t = v.Text, from = -(g.BeamEndDistance ?? ext);

        v.Rect(-lx, -ly, lx, ly, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        // Weld around the column, then the column itself (both under the plate).
        double leg = g.ColumnWeldThroat * Math.Sqrt(2);
        v.Rect(-c.H / 2 - leg, -c.B / 2 - leg, c.H / 2 + leg, c.B / 2 + leg, bad.HasFlag(CapPlatePart.ColumnWeld) ? Tone.Fail : Tone.Weld, Stroke.None);
        v.Rect(-c.H / 2, -c.B / 2, c.H / 2, c.B / 2, Tone.Column, Stroke.Hidden);
        v.Rect(-c.H / 2 + c.T, -c.B / 2 + c.T, c.H / 2 - c.T, c.B / 2 - c.T, Tone.Plate, Stroke.Hidden);
        // Beam above: flange edges, web, stiffeners.
        foreach (int s in new[] { -1, 1 })
        {
            v.Line(from, s * b.B / 2, ext, s * b.B / 2, Ink(bad, CapPlatePart.Beam));
            v.Line(from, s * b.Tw / 2, ext, s * b.Tw / 2, Stroke.Hidden);
            if (g.Stiffeners is { } st)
                v.Rect(-st.Ts / 2, s * b.Tw / 2, st.Ts / 2, s * (b.Tw / 2 + st.Bs), StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners));
        }
        if (g.IsBeamEnd) v.Line(from, -b.B / 2, from, b.B / 2, Ink(bad, CapPlatePart.Beam));
        foreach (var (x, y) in Bolts(g))
        {
            v.Add(new Circle(new Pt(x, y), g.Bolt.D0 / 2, Tone.None, Ink(bad, CapPlatePart.Bolts)));
            v.Add(new Circle(new Pt(x, y), g.Bolt.D / 2, BoltTone(bad), Ink(bad, CapPlatePart.Bolts)));
            v.Line(x - g.Bolt.D0, y, x + g.Bolt.D0, y, Stroke.Centre);
            v.Line(x, y - g.Bolt.D0, x, y + g.Bolt.D0, Stroke.Centre);
        }

        double low = -Math.Max(ly, b.B / 2), left = Math.Min(-ext, from);
        v.DimH(-lx, -g.P / 2, low - 2 * t, low, $"{g.E1:0.#}");
        v.DimH(-g.P / 2, g.P / 2, low - 2 * t, low, $"p = {g.P:0.#}");
        v.DimH(g.P / 2, lx, low - 2 * t, low, $"{g.E1:0.#}");
        v.DimH(-lx, lx, low - 4.5 * t, low - 2 * t, $"{g.Lp:0.#}");
        v.DimV(-ly, -g.G / 2, left - 1.5 * t, left, $"{g.E2Plate:0.#}");
        v.DimV(-g.G / 2, g.G / 2, left - 1.5 * t, left, $"g = {g.G:0.#}");
        v.DimV(g.G / 2, ly, left - 1.5 * t, left, $"{g.E2Plate:0.#}");
        v.DimV(-ly, ly, left - 4 * t, left - 1.5 * t, $"{g.Bp:0.#}");

        double tx = ext + 1.5 * t;
        v.Leader(g.P / 2, g.G / 2, tx, g.G / 2, $"4 × {g.Bolt} {g.BoltGrade}", bad.HasFlag(CapPlatePart.Bolts));
        v.Leader(c.H / 2 + leg / 2, c.B / 4, tx, c.B / 4, $"a = {g.ColumnWeldThroat:0.#} all round", bad.HasFlag(CapPlatePart.ColumnWeld));
        v.Leader(lx - 4, -g.G / 2 + 2 * t, tx, -g.G / 2 + 2 * t, $"t = {g.Tp:0.#} {g.PlateSteel}", bad.HasFlag(CapPlatePart.Plate));
        return v.Build("Plan of cap plate (beam above shown as lines)");
    }

    public static View Elevation(CapPlateDesign d)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        var v = new ViewBuilder();
        double half = Math.Max(g.Lp, c.H) / 2 + 60, leg = g.ColumnWeldThroat * Math.Sqrt(2), t = v.Text, from = -(g.BeamEndDistance ?? half);

        v.Rect(-c.H / 2, -g.Tp - ColumnShown, c.H / 2, -g.Tp, Tone.Column);
        v.Rect(from, 0, half, b.H, Tone.Beam, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.Tf, half, b.Tf, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.H - b.Tf, half, b.H - b.Tf, Ink(bad, CapPlatePart.Beam));
        if (g.Stiffeners is { } st)
            v.Rect(-st.Ts / 2, b.Tf, st.Ts / 2, b.H - b.Tf, StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners));
        v.Rect(-g.Lp / 2, -g.Tp, g.Lp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        Welds(v, c.H, g.Tp, leg, bad);
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.P / 2, g, b.Tf, bad);

        double left = Math.Min(from, -g.Lp / 2);
        v.DimV(0, b.H, left - 1.5 * t, left, $"{b.Name}");
        if (g.IsBeamEnd)
        {
            v.DimH(from, 0, b.H + 1.5 * t, b.H, $"{-from:0.#}");
            v.Line(0, -g.Tp - ColumnShown, 0, b.H + 8, Stroke.Centre);
        }
        v.DimH(-c.H / 2, c.H / 2, -g.Tp - ColumnShown - 1.5 * t, -g.Tp - ColumnShown, $"{c.H:0.#}");
        double tx = half + 1.5 * t;
        if (g.Stiffeners is { } s2)
            v.Leader(s2.Ts / 2, b.H * 0.7, tx, b.H * 0.7, $"2 × {s2.Bs:0.#}×{s2.Ts:0.#}, a = {g.StiffenerWeldThroat:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
        v.Leader(g.P / 2, b.Tf + g.Bolt.D * 0.4, tx, b.H * 0.3, $"4 × {g.Bolt} {g.BoltGrade}", bad.HasFlag(CapPlatePart.Bolts));
        v.Leader(g.Lp / 2, -g.Tp / 2, tx, -g.Tp / 2 - t, $"{g.Lp:0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(CapPlatePart.Plate));
        v.Leader(c.H / 2 + leg / 2, -g.Tp - leg / 2, tx, -g.Tp - 2.8 * t, $"a = {g.ColumnWeldThroat:0.#}", bad.HasFlag(CapPlatePart.ColumnWeld));
        v.Leader(c.H / 2 - c.T / 2, -g.Tp - ColumnShown * 0.75, tx, -g.Tp - ColumnShown * 0.75, c.Name);
        return v.Build("Side view, along the beam");
    }

    public static View Section(CapPlateDesign d)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        var v = new ViewBuilder();
        double leg = g.ColumnWeldThroat * Math.Sqrt(2), side = Math.Max(g.Bp, b.B) / 2, t = v.Text;

        // Column cut through its middle: two walls.
        v.Rect(-c.B / 2, -g.Tp - ColumnShown, c.B / 2, -g.Tp, Tone.None);
        foreach (int s in new[] { -1, 1 }) v.Rect(s * c.B / 2, -g.Tp - ColumnShown, s * (c.B / 2 - c.T), -g.Tp, Tone.Column);
        if (g.Stiffeners is { } st)
            foreach (int s in new[] { -1, 1 })
            {
                double y0 = s * b.Tw / 2, y1 = s * (b.Tw / 2 + st.Bs), n = st.Snipe, z0 = b.Tf, z1 = b.H - b.Tf;
                v.Poly(StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners), new(y0 + s * n, z0), new(y1, z0), new(y1, z1), new(y0 + s * n, z1), new(y0, z1 - n), new(y0, z0 + n));
            }
        v.Add(new Polygon(Profile(b), Tone.Beam, Ink(bad, CapPlatePart.Beam)));
        v.Rect(-g.Bp / 2, -g.Tp, g.Bp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        Welds(v, c.B, g.Tp, leg, bad);
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.G / 2, g, b.Tf, bad);

        v.DimH(-g.G / 2, g.G / 2, b.H + 2 * t, b.H, $"g = {g.G:0.#}");
        v.DimH(-c.B / 2, c.B / 2, -g.Tp - ColumnShown - 1.5 * t, -g.Tp - ColumnShown, $"{c.B:0.#}");
        v.Leader(c.B / 2 - c.T / 2, -g.Tp - ColumnShown * 0.6, side + 1.5 * t, -g.Tp - ColumnShown * 0.6, $"t = {c.T:0.#}");
        v.DimV(0, b.H, -side - 1.5 * t, -side, $"{b.H:0.#}");
        v.DimV(-g.Tp, 0, -side - 4 * t, -side, $"{g.Tp:0.#}");
        if (g.Stiffeners is { } s2)
            v.Leader(b.Tw / 2 + s2.Bs * 0.8, b.H * 0.6, side + 1.5 * t, b.H * 0.6, $"{s2.Bs:0.#}×{s2.Ts:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
        return v.Build("Section across the beam");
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
