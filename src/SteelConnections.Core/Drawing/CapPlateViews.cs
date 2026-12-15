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

    /// <param name="above">The column stands on the beam: the same drawing upside down.</param>
    public static IReadOnlyList<View> All(CapPlateDesign d, bool above = false) => new[]
    {
        Plan(d, above ? "Plan of the plate on the beam (beam below shown as lines)" : "Plan of cap plate (beam above shown as lines)"),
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
            ColumnSide(side, d, half);
            ColumnSection(section, d);
        }
        return new[] { side.Build("Side view, along the beam"), section.Build("Section across the beam"), Plan(below, "Plan of the plate below the beam"), Plan(above, "Plan of the plate on top of the beam") };
    }

    private static double Half(CapPlateDesign d) => Math.Max(d.Geometry.Lp, d.Members.Column.H) / 2 + 60;

    public static View Plan(CapPlateDesign d, string title = "Plan of cap plate (beam above shown as lines)")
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
        return v.Build(title);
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
    private static void BeamSide(ViewBuilder v, CapPlateDesign d, double half, CapPlatePart bad, double onTop)
    {
        var (g, b) = (d.Geometry, d.Members.Beam);
        double t = v.Text, from = -(g.BeamEndDistance ?? half);
        v.Rect(from, 0, half, b.H, Tone.Beam, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.Tf, half, b.Tf, Ink(bad, CapPlatePart.Beam));
        v.Line(from, b.H - b.Tf, half, b.H - b.Tf, Ink(bad, CapPlatePart.Beam));
        if (g.Stiffeners is { } st)
        {
            v.Rect(-st.Ts / 2, b.Tf, st.Ts / 2, b.H - b.Tf, StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners));
            v.Leader(st.Ts / 2, b.H / 2, half + 1.5 * t, b.H / 2, $"2 × {st.Bs:0.#}×{st.Ts:0.#}, a = {g.StiffenerWeldThroat:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
        }
        double left = Math.Min(from, -g.Lp / 2);
        v.DimV(0, b.H, left - 1.5 * t, left, $"{b.Name}");
        if (!g.IsBeamEnd) return;
        v.DimH(from, 0, b.H + onTop + (onTop > 0 ? 4 : 1.5) * t, b.H + onTop, $"{-from:0.#}");
        v.Line(0, -g.Tp - ColumnShown, 0, b.H + onTop + 8, Stroke.Centre);
    }

    /// <summary>Column below the beam with its plate, weld and bolts.</summary>
    private static void ColumnSide(ViewBuilder v, CapPlateDesign d, double half)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        double leg = g.ColumnWeldThroat * Math.Sqrt(2), t = v.Text, tx = half + 1.5 * t;
        v.Rect(-c.H / 2, -g.Tp - ColumnShown, c.H / 2, -g.Tp, Tone.Column);
        v.Rect(-g.Lp / 2, -g.Tp, g.Lp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        Welds(v, c.H, g.Tp, leg, bad);
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.P / 2, g, b.Tf, bad);

        v.DimH(-c.H / 2, c.H / 2, -g.Tp - ColumnShown - 1.5 * t, -g.Tp - ColumnShown, $"{c.H:0.#}");
        v.Leader(g.P / 2, b.Tf + g.Bolt.D * 0.4, tx, b.H * 0.25, $"4 × {g.Bolt} {g.BoltGrade}", bad.HasFlag(CapPlatePart.Bolts));
        v.Leader(g.Lp / 2, -g.Tp / 2, tx, -g.Tp / 2 - t, $"{g.Lp:0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(CapPlatePart.Plate));
        v.Leader(c.H / 2 + leg / 2, -g.Tp - leg / 2, tx, -g.Tp - 2.8 * t, $"a = {g.ColumnWeldThroat:0.#}", bad.HasFlag(CapPlatePart.ColumnWeld));
        v.Leader(c.H / 2 - c.T / 2, -g.Tp - ColumnShown * 0.75, tx, -g.Tp - ColumnShown * 0.75, c.Name);
    }

    private static void BeamSection(ViewBuilder v, CapPlateDesign d, CapPlatePart bad)
    {
        var (g, b) = (d.Geometry, d.Members.Beam);
        double side = Math.Max(g.Bp, b.B) / 2, t = v.Text;
        if (g.Stiffeners is { } st)
            foreach (int s in new[] { -1, 1 })
            {
                double y0 = s * b.Tw / 2, y1 = s * (b.Tw / 2 + st.Bs), n = st.Snipe, z0 = b.Tf, z1 = b.H - b.Tf;
                v.Poly(StiffTone(bad), Ink(bad, CapPlatePart.Stiffeners), new(y0 + s * n, z0), new(y1, z0), new(y1, z1), new(y0 + s * n, z1), new(y0, z1 - n), new(y0, z0 + n));
            }
        v.Add(new Polygon(Profile(b), Tone.Beam, Ink(bad, CapPlatePart.Beam)));
        v.DimV(0, b.H, -side - 1.5 * t, -side, $"{b.H:0.#}");
        if (g.Stiffeners is { } s2)
            v.Leader(b.Tw / 2 + s2.Bs * 0.8, b.H * 0.6, side + 1.5 * t, b.H * 0.6, $"{s2.Bs:0.#}×{s2.Ts:0.#}", bad.HasFlag(CapPlatePart.Stiffeners));
    }

    private static void ColumnSection(ViewBuilder v, CapPlateDesign d)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        double leg = g.ColumnWeldThroat * Math.Sqrt(2), side = Math.Max(g.Bp, b.B) / 2, t = v.Text;
        // Column cut through its middle: two walls.
        v.Rect(-c.B / 2, -g.Tp - ColumnShown, c.B / 2, -g.Tp, Tone.None);
        foreach (int s in new[] { -1, 1 }) v.Rect(s * c.B / 2, -g.Tp - ColumnShown, s * (c.B / 2 - c.T), -g.Tp, Tone.Column);
        v.Rect(-g.Bp / 2, -g.Tp, g.Bp / 2, 0, Tone.Plate, Ink(bad, CapPlatePart.Plate));
        Welds(v, c.B, g.Tp, leg, bad);
        foreach (int s in new[] { -1, 1 }) Bolt(v, s * g.G / 2, g, b.Tf, bad);

        double under = -g.Tp - ColumnShown;
        v.DimH(-g.G / 2, g.G / 2, under - 4 * t, under, $"g = {g.G:0.#}");
        v.DimH(-c.B / 2, c.B / 2, under - 1.5 * t, under, $"{c.B:0.#}");
        v.Leader(c.B / 2 - c.T / 2, -g.Tp - ColumnShown * 0.6, side + 1.5 * t, -g.Tp - ColumnShown * 0.6, $"t = {c.T:0.#}");
        v.DimV(-g.Tp, 0, -side - 4 * t, -side, $"{g.Tp:0.#}");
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
