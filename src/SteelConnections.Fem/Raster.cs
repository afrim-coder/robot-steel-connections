using System;
using SteelConnections.Core.Drawing;

namespace SteelConnections.Fem;

/// <summary>Paints triangles and lines pixel by pixel. The part nearest to the viewer wins in every pixel.</summary>
internal sealed class Raster
{
    internal readonly record struct Dot(double X, double Y, double Depth, double Value, double Light);

    private readonly int _w, _h, _fine;
    private readonly float[] _depth;
    private readonly int[] _colour;

    /// <param name="fine">Every pixel is the mean of fine × fine smaller ones.</param>
    public Raster(int width, int height, int fine)
    {
        (_w, _h, _fine) = (width * fine, height * fine, fine);
        _depth = new float[_w * _h];
        _colour = new int[_w * _h];
        for (int i = 0; i < _depth.Length; i++) { _depth[i] = float.MinValue; _colour[i] = 0xFFFFFF; }
    }

    /// <summary>Coordinates in picture pixels, y down. Larger depth is nearer.</summary>
    public void Triangle(Dot a, Dot b, Dot c, Func<double, int> colour)
    {
        (a, b, c) = (Fine(a), Fine(b), Fine(c));
        double area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(area) < 1e-9) return;
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))), x1 = Math.Min(_w - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))), y1 = Math.Min(_h - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
        const double edge = -1e-6;   // pixels on a shared border belong to both: no gaps
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                double v = ((px - a.X) * (c.Y - a.Y) - (py - a.Y) * (c.X - a.X)) / area, w = ((b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X)) / area, u = 1 - v - w;
                if (u < edge || v < edge || w < edge) continue;
                float depth = (float)(u * a.Depth + v * b.Depth + w * c.Depth);
                int i = y * _w + x;
                if (depth <= _depth[i]) continue;
                _depth[i] = depth;
                int rgb = colour(u * a.Value + v * b.Value + w * c.Value);
                double light = Math.Max(0, Math.Min(1, u * a.Light + v * b.Light + w * c.Light));
                _colour[i] = (int)((rgb >> 16 & 255) * light + 0.5) << 16 | (int)((rgb >> 8 & 255) * light + 0.5) << 8 | (int)((rgb & 255) * light + 0.5);
            }
    }

    /// <param name="near">Draw the line also this much behind the surface it lies on.</param>
    public void Line(Dot a, Dot b, int rgb, double near)
    {
        (a, b) = (Fine(a), Fine(b));
        int n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))));
        for (int s = 0; s <= n; s++)
        {
            double t = (double)s / n, depth = a.Depth + t * (b.Depth - a.Depth) + near;
            int x = (int)(a.X + t * (b.X - a.X)), y = (int)(a.Y + t * (b.Y - a.Y));
            for (int dx = 0; dx < _fine; dx++)
                for (int dy = 0; dy < _fine; dy++)
                {
                    int px = x + dx - _fine / 2, py = y + dy - _fine / 2;
                    if (px >= 0 && py >= 0 && px < _w && py < _h && depth >= _depth[py * _w + px]) _colour[py * _w + px] = rgb;
                }
        }
    }

    private Dot Fine(Dot d) => d with { X = d.X * _fine, Y = d.Y * _fine };

    public Picture ToPicture(Pt low, Pt high)
    {
        int w = _w / _fine, h = _h / _fine, all = _fine * _fine;
        var result = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0;
                for (int dy = 0; dy < _fine; dy++)
                    for (int dx = 0; dx < _fine; dx++)
                    {
                        int c = _colour[(y * _fine + dy) * _w + x * _fine + dx];
                        r += c >> 16 & 255; g += c >> 8 & 255; b += c & 255;
                    }
                result[y * w + x] = r / all << 16 | g / all << 8 | b / all;
            }
        return new Picture(low, high, w, h, result);
    }
}
