using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// 3D view as flat shaded polygons, far to near. Large faces are cut into tiles so that sorting by
/// depth also works where parts touch.
/// </summary>
public static class CapPlate3D
{
    private readonly record struct V3(double X, double Y, double Z)
    {
        public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public V3 Unit() { double l = Math.Sqrt(Dot(this)); return this * (1 / l); }
    }

    /// <param name="yaw">Turn around the vertical axis, degrees.</param>
    /// <param name="pitch">Look-down angle, degrees. Negative looks up from below.</param>
    public static View Create(CapPlateDesign d, double yaw = 35, double pitch = 18)
    {
        var (g, b, c, bad) = (d.Geometry, d.Members.Beam, d.Members.Column, CapPlateParts.Failing(d));
        Tone T(CapPlatePart p, Tone normal) => bad.HasFlag(p) ? Tone.Fail : normal;
        double ry = yaw * Math.PI / 180, rp = pitch * Math.PI / 180;
        var toEye = new V3(Math.Cos(rp) * Math.Sin(ry), -Math.Cos(rp) * Math.Cos(ry), Math.Sin(rp));
        var right = new V3(Math.Cos(ry), Math.Sin(ry), 0);
        var up = toEye.Cross(right);
        var light = (toEye + up * 0.6 - right * 0.4).Unit();
        var faces = new List<(double Depth, List<Primitive> Items)>();

        double bias = 0;   // moves a part forward in the drawing order
        void Face(V3 o, V3 u, V3 w, Tone tone)   // parallelogram, outward normal u × w
        {
            var n = u.Cross(w).Unit();
            if (n.Dot(toEye) <= 1e-6) return;
            double shade = 0.55 + 0.45 * Math.Max(0, n.Dot(light));
            int nu = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(u.Dot(u)) / 20)), nw = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(w.Dot(w)) / 20));
            V3 du = u * (1.0 / nu), dw = w * (1.0 / nw);
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nw; j++)
                {
                    V3 p0 = o + du * i + dw * j, p1 = p0 + du, p2 = p1 + dw, p3 = p0 + dw;
                    var items = new List<Primitive> { new Polygon(new[] { S(p0), S(p1), S(p2), S(p3) }, tone, Stroke.None, shade) };
                    if (j == 0) items.Add(new Line(S(p0), S(p1), Stroke.Solid));
                    if (i == nu - 1) items.Add(new Line(S(p1), S(p2), Stroke.Solid));
                    if (j == nw - 1) items.Add(new Line(S(p2), S(p3), Stroke.Solid));
                    if (i == 0) items.Add(new Line(S(p3), S(p0), Stroke.Solid));
                    faces.Add((((p0 + p2) * 0.5).Dot(toEye) + bias, items));
                }
        }
        Pt S(V3 p) => new(p.Dot(right), p.Dot(up));

        void Box(double x0, double x1, double y0, double y1, double z0, double z1, Tone tone)
        {
            V3 x = new(x1 - x0, 0, 0), y = new(0, y1 - y0, 0), z = new(0, 0, z1 - z0);
            V3 a = new(x0, y0, z0), e = new(x1, y1, z1);
            Face(a, x, z, tone); Face(a, z, y, tone); Face(a, y, x, tone);
            Face(e, x * -1, y * -1, tone);
            Face(e, y * -1, z * -1, tone); Face(e, z * -1, x * -1, tone);
        }
        void Prism(double cx, double cy, double r, int sides, double z0, double z1, Tone tone)
        {
            var ring = Enumerable.Range(0, sides).Select(i => 2 * Math.PI * i / sides)
                .Select(a => new V3(cx + r * Math.Cos(a), cy + r * Math.Sin(a), 0)).ToList();
            for (int i = 0; i < sides; i++)
                Face(ring[i] + new V3(0, 0, z0), ring[(i + 1) % sides] - ring[i], new V3(0, 0, z1 - z0), tone);
            foreach (bool top in new[] { true, false })
            {
                if ((top ? toEye.Z : -toEye.Z) <= 1e-6) continue;
                double z = top ? z1 : z0;
                var cap = new Polygon(ring.Select(p => S(p + new V3(0, 0, z))).ToList(), tone, Stroke.Solid, 0.55 + 0.45 * Math.Max(0, (top ? 1 : -1) * light.Z));
                faces.Add((new V3(cx, cy, z).Dot(toEye) + 1, new List<Primitive> { cap }));
            }
        }

        double half = Math.Max(g.Lp, c.H) / 2 + 90, leg = g.ColumnWeldThroat * Math.Sqrt(2);
        var beam = Tone.Beam;   // never red here: it would hide the bolts; the flat views show it
        Box(-half, half, -b.B / 2, b.B / 2, 0, b.Tf, beam);
        Box(-half, half, -b.Tw / 2, b.Tw / 2, b.Tf, b.H - b.Tf, beam);
        Box(-half, half, -b.B / 2, b.B / 2, b.H - b.Tf, b.H, beam);
        if (g.Stiffeners is { } st)
        {
            var tone = T(CapPlatePart.Stiffeners, Tone.Stiffener);
            foreach (int side in new[] { -1, 1 })
            {
                // Stands on the bottom flange: in front of it from above, behind it from below.
                // Only on the side facing the eye; the one behind the web must stay behind it.
                bias = side * toEye.Y > 0 ? 15 * Math.Sign(toEye.Z) : 0;
                double y0 = side * b.Tw / 2, y1 = side * (b.Tw / 2 + st.Bs);
                Box(-st.Ts / 2, st.Ts / 2, Math.Min(y0, y1), Math.Max(y0, y1), b.Tf, b.H - b.Tf, tone);
            }
            bias = 0;
        }
        Box(-g.Lp / 2, g.Lp / 2, -g.Bp / 2, g.Bp / 2, -g.Tp, 0, T(CapPlatePart.Plate, Tone.Plate));
        Box(-c.H / 2 - leg, c.H / 2 + leg, -c.B / 2 - leg, c.B / 2 + leg, -g.Tp - leg, -g.Tp, T(CapPlatePart.ColumnWeld, Tone.Weld));
        Box(-c.H / 2, c.H / 2, -c.B / 2, c.B / 2, -g.Tp - 180, -g.Tp - leg, Tone.Column);
        var boltTone = T(CapPlatePart.Bolts, Tone.Bolt);
        foreach (var (x, y) in CapPlateViews.Bolts(g))
        {
            double db = g.Bolt.D;
            Prism(x, y, g.Bolt.Dm / 2, 6, b.Tf, b.Tf + 0.8 * db, boltTone);
            Prism(x, y, db / 2, 10, b.Tf + 0.8 * db, b.Tf + 1.1 * db, boltTone);
            Prism(x, y, g.Bolt.Dm / 2, 6, -g.Tp - 0.65 * db, -g.Tp, boltTone);
        }

        var v = new ViewBuilder();
        foreach (var f in faces.OrderBy(f => f.Depth))
            foreach (var p in f.Items) v.Add(p);
        return v.Build("3D view (drag to turn)");
    }
}
