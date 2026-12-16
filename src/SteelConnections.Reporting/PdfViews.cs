using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using SteelConnections.Core.Drawing;

namespace SteelConnections.Reporting;

/// <summary>Draws the shared connection views on a PDF page. Same look as the plugin window.</summary>
internal static class PdfViews
{
    private static readonly Dictionary<Tone, (int R, int G, int B)> Fills = new()
    {
        [Tone.Paper] = (255, 255, 255), [Tone.Beam] = (196, 212, 230), [Tone.Plate] = (250, 214, 140), [Tone.Column] = (190, 200, 190), [Tone.Stiffener] = (150, 200, 160),
        [Tone.Bolt] = (95, 105, 120), [Tone.Weld] = (235, 130, 40), [Tone.Concrete] = (222, 222, 218), [Tone.Grout] = (198, 192, 180), [Tone.Fail] = (235, 75, 65),
    };

    public static void Draw(XGraphics g, View v, XRect cell)
    {
        g.DrawString(v.Title, new XFont("Arial", 9, XFontStyleEx.Bold), XBrushes.Black, cell.X + 2, cell.Y + 9);
        const double top = 16, pad = 4;
        double w = v.MaxX - v.MinX, h = v.MaxY - v.MinY;
        double k = Math.Min((cell.Width - 2 * pad) / w, (cell.Height - top - pad) / h);
        double ox = cell.X + (cell.Width - w * k) / 2 - v.MinX * k, oy = cell.Y + top + (cell.Height - top - pad + h * k) / 2 + v.MinY * k;
        XPoint P(Pt p) => new(ox + p.X * k, oy - p.Y * k);

        var solid = new XPen(XColor.FromArgb(45, 50, 60), 0.5);
        var hidden = new XPen(XColor.FromArgb(90, 95, 105), 0.5) { DashStyle = XDashStyle.Dash };
        var centre = new XPen(XColor.FromArgb(130, 130, 130), 0.4) { DashStyle = XDashStyle.DashDot };
        var dim = new XPen(XColor.FromArgb(60, 90, 160), 0.4);
        var fail = new XPen(XColor.FromArgb(200, 20, 20), 1.2);
        XPen? For(Stroke s) => s switch { Stroke.Solid => solid, Stroke.Hidden => hidden, Stroke.Centre => centre, Stroke.Dimension => dim, Stroke.Fail => fail, _ => null };
        XColor Colour(Tone t, double light) { var c = Fills[t]; return XColor.FromArgb((int)(c.R * light), (int)(c.G * light), (int)(c.B * light)); }

        foreach (var item in v.Primitives)
            switch (item)
            {
                case Polygon p:
                    var pts = p.Points.Select(P).ToArray();
                    if (p.Fill != Tone.None || p.Colour != null)
                    {
                        var c = p.Colour is { } rgb
                            ? XColor.FromArgb((int)((rgb >> 16 & 255) * p.Light), (int)((rgb >> 8 & 255) * p.Light), (int)((rgb & 255) * p.Light))
                            : Colour(p.Fill, p.Light);
                        // Tiles of the 3D view get a hairline in their own colour, so no gaps show between them.
                        if (p.Stroke == Stroke.None) g.DrawPolygon(new XPen(c, 0.8), new XSolidBrush(c), pts, XFillMode.Winding);
                        else g.DrawPolygon(new XSolidBrush(c), pts, XFillMode.Winding);
                    }
                    if (For(p.Stroke) is { } edge) g.DrawPolygon(edge, pts);
                    break;
                case Picture i:
                    XPoint from = P(new Pt(i.Low.X, i.High.Y)), to = P(new Pt(i.High.X, i.Low.Y));
                    using (var file = Bmp(i))
                    using (var image = XImage.FromStream(file)) g.DrawImage(image, from.X, from.Y, to.X - from.X, to.Y - from.Y);
                    break;
                case Line l when For(l.Stroke) is { } pen:
                    g.DrawLine(pen, P(l.A), P(l.B));
                    break;
                case Circle c:
                    var m = P(c.Centre);
                    double r = c.Radius * k;
                    if (c.Fill != Tone.None) g.DrawEllipse(new XSolidBrush(Colour(c.Fill, 1)), m.X - r, m.Y - r, 2 * r, 2 * r);
                    if (For(c.Stroke) is { } ring) g.DrawEllipse(ring, m.X - r, m.Y - r, 2 * r, 2 * r);
                    break;
                case Label t:
                    var font = new XFont("Arial", Math.Max(5.5, t.Size * k * 0.75));
                    var format = new XStringFormat
                    { Alignment = t.Anchor < 0 ? XStringAlignment.Near : t.Anchor > 0 ? XStringAlignment.Far : XStringAlignment.Center, LineAlignment = XLineAlignment.Center };
                    var at = P(t.At);
                    var state = g.Save();
                    if (t.Vertical) g.RotateAtTransform(-90, at);
                    g.DrawString(t.Text, font, t.Fail ? XBrushes.Firebrick : XBrushes.Black, at, format);
                    g.Restore(state);
                    break;
            }
    }

    /// <summary>The picture as a bitmap file of 24 bits per pixel.</summary>
    private static MemoryStream Bmp(Picture i)
    {
        int row = (i.Width * 3 + 3) / 4 * 4;
        var file = new MemoryStream(54 + row * i.Height);
        var w = new BinaryWriter(file);
        w.Write((byte)'B'); w.Write((byte)'M'); w.Write(54 + row * i.Height); w.Write(0); w.Write(54);
        w.Write(40); w.Write(i.Width); w.Write(i.Height); w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(row * i.Height);
        w.Write(5906); w.Write(5906); w.Write(0); w.Write(0);
        var line = new byte[row];
        for (int y = i.Height - 1; y >= 0; y--)   // from the bottom up
        {
            for (int x = 0; x < i.Width; x++)
            {
                int c = i.Rgb[y * i.Width + x];
                (line[3 * x], line[3 * x + 1], line[3 * x + 2]) = ((byte)c, (byte)(c >> 8), (byte)(c >> 16));
            }
            w.Write(line);
        }
        file.Position = 0;
        return file;
    }
}
