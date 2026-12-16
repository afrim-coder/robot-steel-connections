using System;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>3D view of a cap plate connection.</summary>
public static class CapPlate3D
{
    /// <param name="yaw">Turn around the vertical axis, degrees.</param>
    /// <param name="pitch">Look-down angle, degrees. Negative looks up from below.</param>
    /// <param name="above">The column stands on the beam.</param>
    public static View Create(CapPlateDesign d, double yaw = 35, double pitch = 18, bool above = false)
    {
        var s = new Scene3D(yaw, pitch);
        Beam(s, d, Half(d), CapPlateParts.Failing(d));
        if (above) s.Mirror = d.Members.Beam.H;
        Column(s, d);
        return s.Build();
    }

    /// <summary>A column below and one above the beam.</summary>
    public static View Stacked(CapPlateDesign below, CapPlateDesign above, double yaw = 35, double pitch = 18)
    {
        var s = new Scene3D(yaw, pitch);
        Beam(s, below, Math.Max(Half(below), Half(above)), CapPlateParts.Failing(below) | CapPlateParts.Failing(above));
        Column(s, below);
        s.Mirror = below.Members.Beam.H;
        Column(s, above, "top");
        return s.Build();
    }

    private static double Half(CapPlateDesign d) => CapPlateViews.Along(d.Geometry.Lp, d.Geometry.Bp, d.Geometry) / 2 + 90;

    internal static void Beam(Scene3D s, CapPlateDesign d, double half, CapPlatePart bad)
    {
        var (g, b) = (d.Geometry, d.Members.Beam);
        double from = -(g.BeamEndDistance ?? half);
        var beam = Tone.Beam;   // never red here: it would hide the bolts; the flat views show it
        s.Box(from, half, -b.B / 2, b.B / 2, 0, b.Tf, beam);
        s.Box(from, half, -b.Tw / 2, b.Tw / 2, b.Tf, b.H - b.Tf, beam);
        s.Box(from, half, -b.B / 2, b.B / 2, b.H - b.Tf, b.H, beam);
        if (g.Stiffeners is not { } st) return;
        var tone = bad.HasFlag(CapPlatePart.Stiffeners) ? Tone.Fail : Tone.Stiffener;
        s.Part = "stiffener:web";
        foreach (int side in new[] { -1, 1 })
        {
            // Stands on the bottom flange: in front of it from above, behind it from below.
            // Only on the side facing the eye; the one behind the web must stay behind it.
            s.Bias = side * s.EyeY > 0 ? 15 * Math.Sign(s.EyeZ) : 0;
            double y0 = side * b.Tw / 2, y1 = side * (b.Tw / 2 + st.Bs);
            s.Box(-st.Ts / 2, st.Ts / 2, Math.Min(y0, y1), Math.Max(y0, y1), b.Tf, b.H - b.Tf, tone);
        }
        (s.Bias, s.Part) = (0, null);
    }

    /// <summary>Column below the beam with its plate, weld and bolts.</summary>
    internal static void Column(Scene3D s, CapPlateDesign d, string role = "cap")
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        Tone T(CapPlatePart p, Tone normal) => bad.HasFlag(p) ? Tone.Fail : normal;
        double leg = g.ColumnWeldThroat * Math.Sqrt(2);
        var frame = s.Frame;
        s.Part = "plate:" + role;
        s.Frame = (frame.Turn - g.SkewDeg, frame.X, frame.Y, frame.Z);   // plate and column are square to each other, the bolts follow the beam
        s.Box(-g.Lp / 2, g.Lp / 2, -g.Bp / 2, g.Bp / 2, -g.Tp, 0, T(CapPlatePart.Plate, Tone.Plate));
        s.Part = "weld:" + role;
        s.Box(-c.H / 2 - leg, c.H / 2 + leg, -c.B / 2 - leg, c.B / 2 + leg, -g.Tp - leg, -g.Tp, T(CapPlatePart.ColumnWeld, Tone.Weld));
        s.Part = null;
        s.Box(-c.H / 2, c.H / 2, -c.B / 2, c.B / 2, -g.Tp - 180, -g.Tp - leg, Tone.Column);
        s.Frame = frame;
        var boltTone = T(CapPlatePart.Bolts, Tone.Bolt);
        s.Part = "bolts:" + role;
        foreach (var (x, y) in CapPlateViews.Bolts(g))
        {
            double db = g.Bolt.D;
            s.Prism(x, y, g.Bolt.Dm / 2, 6, b.Tf, b.Tf + 0.8 * db, boltTone);
            s.Prism(x, y, db / 2, 10, b.Tf + 0.8 * db, b.Tf + 1.1 * db, boltTone);
            s.Prism(x, y, g.Bolt.Dm / 2, 6, -g.Tp - 0.65 * db, -g.Tp, boltTone);
        }
        s.Part = null;
    }
}
