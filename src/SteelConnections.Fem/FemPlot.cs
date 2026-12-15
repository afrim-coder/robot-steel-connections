using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Drawing;

namespace SteelConnections.Fem;

public enum FemMap { Displacement, Stress, PlasticStrain }

/// <summary>FEM result in smooth colours on the deformed shape.</summary>
public static class FemPlot
{
    private const int Marks = 5, BoltColour = 0x5F6978, EdgeColour = 0x2D323C;

    /// <param name="scale">How much the displacement is enlarged; 0 picks a readable value.</param>
    /// <param name="pixels">Size of the longer side of the picture.</param>
    /// <param name="quick">Rougher, for while the user turns the model.</param>
    public static View Create(CapPlateFemResult r, FemMap map, double yaw = 35, double pitch = 18, double scale = 0, int pixels = 1400, bool quick = false)
    {
        var mesh = r.Model.Mesh;
        if (scale <= 0) scale = AutoScale(r);
        double ry = yaw * Math.PI / 180, rp = pitch * Math.PI / 180;
        var eye = new Vec3(Math.Cos(rp) * Math.Sin(ry), -Math.Cos(rp) * Math.Cos(ry), Math.Sin(rp));
        var right = new Vec3(Math.Cos(ry), Math.Sin(ry), 0);
        var up = eye.Cross(right);
        var light = new Vec3(eye.X + 0.6 * up.X - 0.4 * right.X, eye.Y + 0.6 * up.Y - 0.4 * right.Y, eye.Z + 0.6 * up.Z - 0.4 * right.Z);
        double lightLength = light.Length;

        var surface = r.Surface;
        var values = surface.Values(map);
        double top = Math.Max(1e-9, map switch { FemMap.Displacement => r.MaxDisplacement, FemMap.Stress => r.MaxStress, _ => r.MaxPlasticStrain });

        var moved = new Vec3[mesh.Nodes.Count];
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        foreach (int n in surface.Faces.SelectMany(f => f.Corners).Select(c => c.Node).Distinct())
        {
            var p = mesh.Nodes[n];
            if (r.Displacement.TryGetValue(n, out var u)) p = new Vec3(p.X + scale * u.X, p.Y + scale * u.Y, p.Z + scale * u.Z);
            p = moved[n] = new Vec3(p.Dot(right), p.Dot(up), p.Dot(eye));   // across, up, towards the viewer
            (x0, x1, y0, y1) = (Math.Min(x0, p.X), Math.Max(x1, p.X), Math.Min(y0, p.Y), Math.Max(y1, p.Y));
        }
        (x0, x1, y0, y1) = (x0 - 2, x1 + 2, y0 - 2, y1 + 2);

        // Light on each side of each part, averaged at the corners so a bent plate looks round
        var normals = new Vec3[surface.SideCount];
        var facing = new bool[surface.Faces.Count];
        for (int i = 0; i < facing.Length; i++)
        {
            var c = surface.Faces[i].Corners;
            var n = (moved[c[2].Node] - moved[c[0].Node]).Cross(moved[c[3].Node] - moved[c[1].Node]);   // outward
            facing[i] = n.Z > 0;
            foreach (var q in c) normals[q.Side] += n;
        }
        var lit = new Vec3(light.Dot(right) / lightLength, light.Dot(up) / lightLength, light.Dot(eye) / lightLength);
        var shade = normals.Select(n => 0.74 + 0.26 * Math.Max(0, n.Dot(lit)) / Math.Max(1e-12, n.Length)).ToArray();

        double perPixel = Math.Max(x1 - x0, y1 - y0) / Math.Max(50, pixels);
        var raster = new Raster((int)Math.Ceiling((x1 - x0) / perPixel), (int)Math.Ceiling((y1 - y0) / perPixel), quick ? 1 : 2);
        Raster.Dot At(FemSurface.Corner c) { var p = moved[c.Node]; return new((p.X - x0) / perPixel, (y1 - p.Y) / perPixel, p.Z, values[c.Value] / top, shade[c.Side]); }
        for (int i = 0; i < facing.Length; i++)
        {
            if (!facing[i]) continue;
            var (corners, bolt) = surface.Faces[i];
            var d = corners.Select(At).ToArray();
            var middle = new Raster.Dot(d.Average(q => q.X), d.Average(q => q.Y), d.Average(q => q.Depth), d.Average(q => q.Value), d.Average(q => q.Light));
            Func<double, int> colour = bolt ? _ => BoltColour : Colour;
            for (int k = 0; k < 4; k++) raster.Triangle(d[k], d[(k + 1) % 4], middle, colour);
        }
        foreach (var (a, b, faceA, faceB) in surface.Edges)
            if (facing[faceA] || facing[faceB])
                raster.Line(At(new(a, 0, 0)), At(new(b, 0, 0)), EdgeColour, 1 + 3 * perPixel);

        var v = new ViewBuilder { Text = 20 };
        v.Add(raster.ToPicture(new Pt(x0, y0), new Pt(x1, y1)));

        const int steps = 60;
        double lx = x1 + 30, length = (y1 - y0) * 0.75, ly = (y0 + y1) / 2 - length / 2;
        for (int i = 0; i < steps; i++)
            v.Add(new Polygon(new[] { new Pt(lx, ly + i * length / steps), new Pt(lx + 26, ly + i * length / steps), new Pt(lx + 26, ly + (i + 1) * length / steps), new Pt(lx, ly + (i + 1) * length / steps) },
                Tone.None, Stroke.None, 1, Colour((i + 0.5) / steps)));
        v.Rect(lx, ly, lx + 26, ly + length, Tone.None);
        for (int i = 0; i <= Marks; i++)
        {
            v.Line(lx + 26, ly + i * length / Marks, lx + 31, ly + i * length / Marks, Stroke.Solid);
            v.Add(new Label(new Pt(lx + 36, ly + i * length / Marks), Text(map, top * i / Marks), -1, 18));
        }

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

    /// <summary>Blue, cyan, green, yellow, red without steps: what engineers know from other FEM programs.</summary>
    private static int Colour(double t)
    {
        double x = Math.Max(0, Math.Min(1, t)) * (Stops.Length - 1);
        int i = Math.Min(Stops.Length - 2, (int)x);
        int C(int c) => (int)(Stops[i][c] + (x - i) * (Stops[i + 1][c] - Stops[i][c]));
        return C(0) << 16 | C(1) << 8 | C(2);
    }
    private static readonly int[][] Stops = { new[] { 49, 84, 190 }, new[] { 60, 180, 215 }, new[] { 95, 190, 95 }, new[] { 250, 215, 70 }, new[] { 215, 45, 40 } };
}
