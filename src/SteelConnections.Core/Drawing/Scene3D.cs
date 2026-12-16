using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// 3D view as flat shaded polygons, far to near. Large faces are cut into tiles so that sorting by
/// depth also works where parts touch. Z is up.
/// </summary>
internal sealed class Scene3D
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

    private readonly V3 _toEye, _right, _up, _light;
    private readonly List<(double Depth, string? Part, List<Primitive> Items)> _faces = new();

    /// <param name="yaw">Turn around the vertical axis, degrees.</param>
    /// <param name="pitch">Look-down angle, degrees. Negative looks up from below.</param>
    public Scene3D(double yaw, double pitch)
    {
        double ry = yaw * Math.PI / 180, rp = pitch * Math.PI / 180;
        _toEye = new V3(Math.Cos(rp) * Math.Sin(ry), -Math.Cos(rp) * Math.Cos(ry), Math.Sin(rp));
        _right = new V3(Math.Cos(ry), Math.Sin(ry), 0);
        _up = _toEye.Cross(_right);
        _light = (_toEye + _up * 0.6 - _right * 0.4).Unit();
    }

    /// <summary>The part that what is added next belongs to.</summary>
    public string? Part { get; set; }
    /// <summary>Moves the next parts forward in the drawing order, mm.</summary>
    public double Bias { get; set; }
    /// <summary>Turns the next upright parts upside down: z becomes this height minus z.</summary>
    public double? Mirror { get; set; }
    /// <summary>Turns the next parts about the vertical axis, degrees counterclockwise seen from above, then moves them.</summary>
    public (double Turn, double X, double Y, double Z) Frame { get; set; }
    private V3 Turned(V3 p, int way = 1)
    {
        double a = way * Frame.Turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        return new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos, p.Z);
    }
    private V3 Placed(V3 p) => Turned(p) + new V3(Frame.X, Frame.Y, Frame.Z);

    /// <summary>Direction to the viewer, in the axes of the parts now added.</summary>
    public double EyeX => Turned(_toEye, -1).X;
    public double EyeY => Turned(_toEye, -1).Y;
    public double EyeZ => _toEye.Z;

    private Pt S(V3 p) => new(p.Dot(_right), p.Dot(_up));

    private void Face(V3 o, V3 u, V3 w, Tone tone)   // parallelogram, outward normal u × w
    {
        (o, u, w) = (Placed(o), Turned(u), Turned(w));
        var n = u.Cross(w);
        if (n.Dot(n) < 1e-9) return;   // a part without size, such as a notch of 0 mm, has no faces
        n = n.Unit();
        if (n.Dot(_toEye) <= 1e-6) return;
        double shade = 0.55 + 0.45 * Math.Max(0, n.Dot(_light));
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
                _faces.Add((((p0 + p2) * 0.5).Dot(_toEye) + Bias, Part, items));
            }
    }

    public void Box(double x0, double x1, double y0, double y1, double z0, double z1, Tone tone)
    {
        if (Mirror is { } h) (z0, z1) = (h - z1, h - z0);
        V3 x = new(x1 - x0, 0, 0), y = new(0, y1 - y0, 0), z = new(0, 0, z1 - z0);
        V3 a = new(x0, y0, z0), e = new(x1, y1, z1);
        Face(a, x, z, tone); Face(a, z, y, tone); Face(a, y, x, tone);
        Face(e, x * -1, y * -1, tone);
        Face(e, y * -1, z * -1, tone); Face(e, z * -1, x * -1, tone);
    }
    /// <summary>Round or hexagonal part standing upright.</summary>
    public void Prism(double cx, double cy, double r, int sides, double z0, double z1, Tone tone)
    {
        if (Mirror is { } h) (z0, z1) = (h - z1, h - z0);
        Prism(new V3(cx, cy, 0), new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, 0, 1), r, sides, z0, z1, tone);
    }
    /// <summary>The same lying along y.</summary>
    public void PrismY(double cx, double cz, double r, int sides, double y0, double y1, Tone tone) =>
        Prism(new V3(cx, 0, cz), new V3(0, 0, 1), new V3(1, 0, 0), new V3(0, 1, 0), r, sides, y0, y1, tone);

    /// <summary>The same lying along x.</summary>
    public void PrismX(double cy, double cz, double r, int sides, double x0, double x1, Tone tone) =>
        Prism(new V3(0, cy, cz), new V3(0, 1, 0), new V3(0, 0, 1), new V3(1, 0, 0), r, sides, x0, x1, tone);

    private void Prism(V3 centre, V3 u, V3 w, V3 axis, double r, int sides, double from, double to, Tone tone)   // u × w = axis
    {
        var ring = Enumerable.Range(0, sides).Select(i => 2 * Math.PI * i / sides)
            .Select(a => centre + u * (r * Math.Cos(a)) + w * (r * Math.Sin(a))).ToList();
        for (int i = 0; i < sides; i++)
            Face(ring[i] + axis * from, ring[(i + 1) % sides] - ring[i], axis * (to - from), tone);
        ring = ring.Select(Placed).ToList(); centre = Placed(centre); axis = Turned(axis);
        foreach (int end in new[] { 1, -1 })
        {
            if (end * axis.Dot(_toEye) <= 1e-6) continue;
            V3 move = axis * (end > 0 ? to : from);
            var cap = new Polygon(ring.Select(p => S(p + move)).ToList(), tone, Stroke.Solid, 0.55 + 0.45 * Math.Max(0, end * axis.Dot(_light)));
            _faces.Add(((centre + move).Dot(_toEye) + 1 + Bias, Part, new List<Primitive> { cap }));
        }
    }

    public View Build(string title = "3D view (drag to turn)")
    {
        var v = new ViewBuilder();
        foreach (var f in _faces.OrderBy(f => f.Depth))
        {
            v.Part = f.Part;
            foreach (var p in f.Items) v.Add(p);
        }
        return v.Build(title);
    }
}
