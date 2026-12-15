using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Drawing;

namespace SteelConnections.Fem;

public enum FemMap { Displacement, Stress, PlasticStrain }

/// <summary>FEM result in colour on the deformed shape, drawn far to near.</summary>
public static class FemPlot
{
    private const int Bands = 10;

    /// <param name="scale">How much the displacement is enlarged; 0 picks a readable value.</param>
    /// <param name="smooth">Smooth colours: element results averaged to the nodes (per part, so jumps between parts stay),
    /// each face split into small patches with interpolated values, and a continuous colour scale. False = flat
    /// element colours in ten bands.</param>
    public static View Create(CapPlateFemResult r, FemMap map, double yaw = 35, double pitch = 18, double scale = 0, bool smooth = true)
    {
        var mesh = r.Model.Mesh;
        if (scale <= 0) scale = AutoScale(r);
        double ry = yaw * Math.PI / 180, rp = pitch * Math.PI / 180;
        var eye = new Vec3(Math.Cos(rp) * Math.Sin(ry), -Math.Cos(rp) * Math.Cos(ry), Math.Sin(rp));
        var right = new Vec3(Math.Cos(ry), Math.Sin(ry), 0);
        var up = eye.Cross(right);
        var light = new Vec3(eye.X + 0.6 * up.X - 0.4 * right.X, eye.Y + 0.6 * up.Y - 0.4 * right.Y, eye.Z + 0.6 * up.Z - 0.4 * right.Z);
        double lightLength = light.Length;

        Vec3 At(int n)
        {
            var p = mesh.Nodes[n];
            return r.Displacement.TryGetValue(n, out var u) ? new Vec3(p.X + scale * u.X, p.Y + scale * u.Y, p.Z + scale * u.Z) : p;
        }
        Pt S(Vec3 p) => new(p.Dot(right), p.Dot(up));
        double Value(FeElement e) => map switch
        {
            FemMap.Displacement => e.Nodes.Max(n => r.Displacement.TryGetValue(n, out var u) ? u.Length : 0),
            FemMap.Stress => r.Stress.TryGetValue(e.Id, out double s) ? s : 0,
            _ => r.PlasticStrain.TryGetValue(e.Id, out double s) ? s : 0,
        };
        // Nodal values per part: average of the elements of that part around the node
        var nodal = new Dictionary<(int Node, string Set), (double Sum, int Count)>();
        if (smooth && map != FemMap.Displacement)
            foreach (var e in mesh.Elements.Where(x => x.Kind == ElementKind.Solid8))
            {
                double ev = Value(e);
                foreach (var nd in e.Nodes)
                {
                    nodal.TryGetValue((nd, e.Set), out var a);
                    nodal[(nd, e.Set)] = (a.Sum + ev, a.Count + 1);
                }
            }
        double NodeValue(int nd, FeElement e) => map == FemMap.Displacement
            ? (r.Displacement.TryGetValue(nd, out var u) ? u.Length : 0)
            : nodal.TryGetValue((nd, e.Set), out var a) && a.Count > 0 ? a.Sum / a.Count : Value(e);
        double top = Math.Max(1e-9, map switch { FemMap.Displacement => r.MaxDisplacement, FemMap.Stress => r.MaxStress, _ => r.MaxPlasticStrain });

        var faces = new List<(double Depth, Primitive Item)>();
        foreach (var (e, nodes) in mesh.Surface)
        {
            var p = nodes.Select(At).ToArray();
            var n = (p[2] - p[0]).Cross(p[3] - p[1]);   // outward
            if (n.Dot(eye) <= 0) continue;
            double shade = 0.78 + 0.22 * Math.Max(0, n.Dot(light)) / Math.Max(1e-12, n.Length * lightLength);
            bool bolt = mesh.Materials[e.Set] == "BOLTSTEEL";
            double depth = p.Average(q => q.Dot(eye));
            if (bolt || !smooth)
            {
                faces.Add((depth, new Polygon(p.Select(S).ToArray(), bolt ? Tone.Bolt : Tone.None, Stroke.None, shade, bolt ? null : Colour(Value(e) / top, false))));
                continue;
            }
            // Split the face into k × k patches with bilinear positions and values; k grows with the value change.
            var val = nodes.Select(nd => NodeValue(nd, e) / top).ToArray();
            double range = val.Max() - val.Min();
            int k = range < 0.01 ? 1 : range < 0.05 ? 2 : range < 0.15 ? 3 : 4;
            Vec3 P(double s, double t) => Lerp(Lerp(p[0], p[1], s), Lerp(p[3], p[2], s), t);
            double F(double s, double t) => (val[0] * (1 - s) + val[1] * s) * (1 - t) + (val[3] * (1 - s) + val[2] * s) * t;
            // Patches overlap by a hair so no background shows through the anti-aliased seams.
            const double o = 0.02;
            for (int i = 0; i < k; i++)
            for (int j = 0; j < k; j++)
            {
                double s0 = Math.Max(0, (i - o) / k), s1 = Math.Min(1, (i + 1 + o) / k), t0 = Math.Max(0, (j - o) / k), t1 = Math.Min(1, (j + 1 + o) / k);
                var quad = new[] { P(s0, t0), P(s1, t0), P(s1, t1), P(s0, t1) }.Select(S).ToArray();
                faces.Add((depth, new Polygon(quad, Tone.None, Stroke.None, shade, Colour(F((i + 0.5) / k, (j + 0.5) / k), true))));
            }
        }

        var v = new ViewBuilder { Text = 20 };
        double x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        foreach (var f in faces.OrderBy(f => f.Depth))
        {
            v.Add(f.Item);
            if (f.Item is not Polygon g) continue;
            foreach (var q in g.Points) { x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); }
        }

        double lx = x1 + 30, step = (y1 - y0) * 0.75 / Bands, ly = (y0 + y1) / 2 - step * Bands / 2;
        int legendSteps = smooth ? 5 * Bands : Bands;
        double sub = step * Bands / legendSteps;
        for (int i = 0; i < legendSteps; i++)
            v.Add(new Polygon(new[] { new Pt(lx, ly + i * sub), new Pt(lx + 26, ly + i * sub), new Pt(lx + 26, ly + (i + 1) * sub + (smooth ? 0.3 : 0)), new Pt(lx, ly + (i + 1) * sub + (smooth ? 0.3 : 0)) },
                Tone.None, smooth ? Stroke.None : Stroke.Solid, 1, Colour((i + 0.5) / legendSteps, smooth)));
        for (int i = 0; i <= Bands; i += 2) v.Add(new Label(new Pt(lx + 34, ly + i * step), Text(map, top * i / Bands), -1, 18));

        string title = map switch
        {
            FemMap.Displacement => $"Displacement: largest {r.MaxDisplacement:0.0} mm",
            FemMap.Stress => $"Stress (von Mises): largest {r.MaxStress:0} N/mm², {r.MaxStressPart}",
            _ => $"Plastic strain: largest {r.MaxPlasticStrain * 100:0.00} %, {r.MaxStrainPart} (limit 5 %)",
        };
        return v.Build($"{title}. At {r.LoadFactor * 100:0} % load, shape ×{scale:0.#}");
    }

    /// <summary>A round factor that makes the largest displacement about 5 % of the model length.</summary>
    public static double AutoScale(CapPlateFemResult r)
    {
        double wanted = 0.1 * r.Model.BeamHalfLength / Math.Max(1e-6, r.MaxDisplacement), power = Math.Pow(10, Math.Floor(Math.Log10(wanted)));
        double f = wanted / power;
        return Math.Max(1, (f >= 5 ? 5 : f >= 2 ? 2 : 1) * power);
    }

    private static string Text(FemMap map, double v) => map switch
    { FemMap.Displacement => v.ToString("0.0") + " mm", FemMap.Stress => v.ToString("0"), _ => (v * 100).ToString("0.00") + " %" };

    private static Vec3 Lerp(Vec3 a, Vec3 b, double s) => new(a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s, a.Z + (b.Z - a.Z) * s);

    /// <summary>Blue, cyan, green, yellow, red: what engineers know from other FEM programs. Continuous, or in ten bands.</summary>
    private static int Colour(double t, bool continuous)
    {
        int[][] stops = { new[] { 49, 84, 190 }, new[] { 60, 180, 215 }, new[] { 95, 190, 95 }, new[] { 250, 215, 70 }, new[] { 215, 45, 40 } };
        t = Math.Min(1, Math.Max(0, t));
        double x = continuous ? t * (stops.Length - 1)
                              : Math.Min(Bands - 1, Math.Floor(t * Bands)) / (Bands - 1) * (stops.Length - 1);
        int i = Math.Min(stops.Length - 2, (int)x);
        int C(int c) => (int)(stops[i][c] + (x - i) * (stops[i + 1][c] - stops[i][c]));
        return C(0) << 16 | C(1) << 8 | C(2);
    }
}
