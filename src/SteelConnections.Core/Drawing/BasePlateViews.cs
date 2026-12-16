using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.BasePlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a column base, to scale in mm. x along the column's depth H, y across it, z up;
/// z = 0 is the top of the base plate.
/// </summary>
public static class BasePlateViews
{
    [Flags]
    private enum Part { None = 0, Plate = 1, Anchors = 2, Weld = 4, Grout = 8 }

    /// <summary>Which parts to draw in red for a failing check.</summary>
    private static readonly (string Prefix, Part Part)[] Map =
    {
        ("Detailing: anchor edge", Part.Anchors | Part.Plate), ("Detailing: anchors clear", Part.Anchors), ("Detailing: grout", Part.Grout),
        ("Base plate", Part.Plate), ("Base shear", Part.Anchors), ("Anchor tension", Part.Anchors), ("Column to base plate weld", Part.Weld),
    };
    private static Part Failing(BasePlateDesign d) => FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Outcome.Governing)).Where(c => !c.Passes)
        .Aggregate(Part.None, (all, c) => all | Map.Where(m => c.Name.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault());

    private const double ColumnShown = 160, AnchorShown = 150, ConcreteShown = 190, Around = 60;

    /// <summary>Half width of concrete to draw: the real edge if it is near, else a piece of it.</summary>
    private static double Half(double plate, double? foundation) => Math.Min(plate / 2 + Around, (foundation ?? double.MaxValue) / 2);

    public static IReadOnlyList<View> All(BasePlateDesign d) => new[] { Plan(d), Elevation(d) };

    private static View Plan(BasePlateDesign d)
    {
        var (g, c, bad) = (d.Geometry, d.Members.Column, Failing(d));
        var v = new ViewBuilder();
        double lx = g.Lp / 2, ly = g.Bp / 2, leg = g.WeldThroat * Math.Sqrt(2), t = v.Text;
        double fx = Half(g.Lp, g.FoundationL), fy = Half(g.Bp, g.FoundationB);

        v.Rect(-fx, -fy, fx, fy, Tone.Concrete, Stroke.None);
        v.Part = "plate:base";
        v.Rect(-lx, -ly, lx, ly, Tone.Plate, Ink(bad, Part.Plate));
        v.Part = "weld:base";
        v.Rect(-c.H / 2 - leg, -c.B / 2 - leg, c.H / 2 + leg, c.B / 2 + leg, Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld));
        v.Part = null;
        v.Rect(-c.H / 2, -c.B / 2, c.H / 2, c.B / 2, Tone.Column);
        v.Rect(-c.H / 2 + c.T, -c.B / 2 + c.T, c.H / 2 - c.T, c.B / 2 - c.T, Tone.Concrete);
        v.Part = "plate:base";
        v.Rect(-c.H / 2 + c.T, -c.B / 2 + c.T, c.H / 2 - c.T, c.B / 2 - c.T, Tone.Plate);
        v.Part = "anchors:base";
        foreach (var (x, y) in Anchors(g))
        {
            double r = g.Anchor.D0;
            v.Add(new Circle(new Pt(x, y), g.Anchor.Dm / 2, Tone.None, Ink(bad, Part.Anchors)));
            v.Add(new Circle(new Pt(x, y), g.Anchor.D / 2, Fill(bad, Part.Anchors, Tone.Bolt), Ink(bad, Part.Anchors)));
            v.Line(x - r, y, x + r, y, Stroke.Centre);
            v.Line(x, y - r, x, y + r, Stroke.Centre);
        }

        double ex = (g.Lp - g.Px) / 2, ey = (g.Bp - g.Py) / 2, low = -Math.Max(fy, ly), left = -Math.Max(fx, lx);
        v.Part = "anchors:base";
        v.DimH(-lx, -g.Px / 2, low - 2 * t, low, $"{ex:0.#}");
        v.DimH(-g.Px / 2, g.Px / 2, low - 2 * t, low, $"{g.Px:0.#}");
        v.DimH(g.Px / 2, lx, low - 2 * t, low, $"{ex:0.#}");
        v.Part = "plate:base";
        v.DimH(-lx, lx, low - 4.5 * t, low - 2 * t, $"x: {g.Lp:0.#}");
        v.Part = "anchors:base";
        v.DimV(-ly, -g.Py / 2, left - 1.5 * t, left, $"{ey:0.#}");
        v.DimV(-g.Py / 2, g.Py / 2, left - 1.5 * t, left, $"{g.Py:0.#}");
        v.DimV(g.Py / 2, ly, left - 1.5 * t, left, $"{ey:0.#}");
        v.Part = "plate:base";
        v.DimV(-ly, ly, left - 4 * t, left - 1.5 * t, $"y: {g.Bp:0.#}");

        double tx = -left + 1.5 * t;
        v.Part = "anchors:base";
        v.Leader(g.Px / 2, g.Py / 2, tx, g.Py / 2, $"4 × {g.Anchor} {g.AnchorGrade}", bad.HasFlag(Part.Anchors));
        v.Part = "weld:base";
        v.Leader(c.H / 2 + leg / 2, 0, tx, 0, $"a = {g.WeldThroat:0.#} all round", bad.HasFlag(Part.Weld));
        v.Part = "plate:base";
        v.Leader(lx - 4, -g.Py / 4, tx, -g.Py / 4, $"t = {g.Tp:0.#} {g.PlateSteel}", bad.HasFlag(Part.Plate));
        v.Part = null;
        return v.Build("Plan of base plate");
    }

    private static View Elevation(BasePlateDesign d)
    {
        var (g, c, bad) = (d.Geometry, d.Members.Column, Failing(d));
        var v = new ViewBuilder();
        double half = Half(g.Lp, g.FoundationL), leg = g.WeldThroat * Math.Sqrt(2), t = v.Text, under = -g.Tp, top = under - g.GroutThickness;

        v.Rect(-half, top - ConcreteShown, half, top, Tone.Concrete, Stroke.None);
        v.Line(-half, top, half, top, Stroke.Solid);
        v.Part = "anchors:base";
        if (g.GroutThickness > 0) v.Rect(-g.Lp / 2, top, g.Lp / 2, under, Fill(bad, Part.Grout, Tone.Grout), Ink(bad, Part.Grout));
        v.Part = "plate:base";
        v.Rect(-g.Lp / 2, under, g.Lp / 2, 0, Tone.Plate, Ink(bad, Part.Plate));
        foreach (int s in new[] { -1, 1 })
        {
            v.Part = "anchors:base";
            double x = s * g.Px / 2, r = g.Anchor.D / 2, w = g.Anchor.Dm / 2;
            var (tone, ink) = (Fill(bad, Part.Anchors, Tone.Bolt), Ink(bad, Part.Anchors));
            v.Rect(x - r, top - AnchorShown, x + r, 1.2 * g.Anchor.D, tone, ink);
            v.Rect(x - w, 0, x + w, 0.8 * g.Anchor.D, tone, ink);
            v.Rect(x - w, top - AnchorShown, x + w, top - AnchorShown + 10, tone, ink);
            v.Line(x, top - AnchorShown - 10, x, 1.2 * g.Anchor.D + 10, Stroke.Centre);
        }
        v.Part = null;
        v.Rect(-c.H / 2, 0, c.H / 2, ColumnShown, Tone.Column);
        v.Part = "weld:base";
        foreach (int s in new[] { -1, 1 })
            v.Poly(Fill(bad, Part.Weld, Tone.Weld), Ink(bad, Part.Weld), new(s * c.H / 2, 0), new(s * (c.H / 2 + leg), 0), new(s * c.H / 2, leg));

        v.Part = null;
        v.DimH(-c.H / 2, c.H / 2, ColumnShown + 1.5 * t, ColumnShown, $"{c.H:0.#}");
        v.Part = "anchors:base";
        v.DimH(-g.Px / 2, g.Px / 2, top - ConcreteShown - 2 * t, top - ConcreteShown, $"{g.Px:0.#}");
        double tx = Math.Max(half, g.Lp / 2) + 1.5 * t;
        v.Part = null;
        v.Leader(c.H / 2 - c.T / 2, ColumnShown * 0.8, tx, ColumnShown * 0.8, c.Name);
        v.Part = "weld:base";
        v.Leader(c.H / 2 + leg / 2, leg / 2, tx, ColumnShown * 0.55, $"a = {g.WeldThroat:0.#}", bad.HasFlag(Part.Weld));
        v.Part = "anchors:base";
        v.Leader(g.Px / 2, 0.4 * g.Anchor.D, tx, ColumnShown * 0.3, $"4 × {g.Anchor} {g.AnchorGrade}", bad.HasFlag(Part.Anchors));
        v.Part = "plate:base";
        v.Leader(g.Lp / 2, -g.Tp / 2, tx, 0, $"{g.Lp:0.#}×{g.Bp:0.#}×{g.Tp:0.#}", bad.HasFlag(Part.Plate));
        v.Part = "anchors:base";
        if (g.GroutThickness > 0)
            v.Leader(g.Lp / 2 - 4, (under + top) / 2, tx, Math.Min(-2 * t, (under + top) / 2), $"grout {g.GroutThickness:0.#}", bad.HasFlag(Part.Grout));
        v.Part = "anchors:base";
        v.Leader(g.Lp / 2, top - 60, tx, top - 60, g.Concrete.Name);
        v.Part = "anchors:base";
        v.Leader(g.Px / 2, top - AnchorShown + 20, tx, top - AnchorShown + 20, "length not designed");
        return v.Build("Side view along x");
    }

    /// <param name="yaw">Turn around the vertical axis, degrees.</param>
    /// <param name="pitch">Look-down angle, degrees. Negative looks up from below.</param>
    public static View Create3D(BasePlateDesign d, double yaw = 35, double pitch = 18)
    {
        var (g, c, bad) = (d.Geometry, d.Members.Column, Failing(d));
        var s = new Scene3D(yaw, pitch);
        double leg = g.WeldThroat * Math.Sqrt(2), top = -g.Tp - g.GroutThickness, fx = Half(g.Lp, g.FoundationL), fy = Half(g.Bp, g.FoundationB);
        s.Box(-fx, fx, -fy, fy, top - 80, top, Tone.Concrete);
        s.Part = "anchors:base";
        if (g.GroutThickness > 0) s.Box(-g.Lp / 2, g.Lp / 2, -g.Bp / 2, g.Bp / 2, top, -g.Tp, Fill(bad, Part.Grout, Tone.Grout));
        s.Part = "plate:base";
        s.Box(-g.Lp / 2, g.Lp / 2, -g.Bp / 2, g.Bp / 2, -g.Tp, 0, Fill(bad, Part.Plate, Tone.Plate));
        s.Part = "weld:base";
        s.Box(-c.H / 2 - leg, c.H / 2 + leg, -c.B / 2 - leg, c.B / 2 + leg, 0, leg, Fill(bad, Part.Weld, Tone.Weld));
        s.Part = null;
        s.Box(-c.H / 2, c.H / 2, -c.B / 2, c.B / 2, leg, 200, Tone.Column);
        var tone = Fill(bad, Part.Anchors, Tone.Bolt);
        s.Part = "anchors:base";
        foreach (var (x, y) in Anchors(g))
        {
            s.Prism(x, y, g.Anchor.Dm / 2, 6, 0, 0.8 * g.Anchor.D, tone);
            s.Prism(x, y, g.Anchor.D / 2, 10, 0.8 * g.Anchor.D, 1.2 * g.Anchor.D, tone);
        }
        return s.Build();
    }

    private static IEnumerable<(double X, double Y)> Anchors(BasePlateGeometry g) =>
        from sx in new[] { -1, 1 } from sy in new[] { -1, 1 } select (sx * g.Px / 2, sy * g.Py / 2);
    private static Stroke Ink(Part bad, Part part) => bad.HasFlag(part) ? Stroke.Fail : Stroke.Solid;
    private static Tone Fill(Part bad, Part part, Tone normal) => bad.HasFlag(part) ? Tone.Fail : normal;
}
