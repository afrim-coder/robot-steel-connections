using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Drawing;

/// <summary>Fill colour by part. The renderer (window or PDF) picks the actual colours.</summary>
public enum Tone { None, Paper, Beam, Plate, Column, Stiffener, Bolt, Weld, Concrete, Grout, Fail }

/// <summary>Line type. Fail is the same as Solid but red.</summary>
public enum Stroke { None, Solid, Hidden, Centre, Dimension, Fail }

public readonly record struct Pt(double X, double Y);

public abstract record Primitive
{
    /// <summary>Key of the part it belongs to, as in PartSlot. Null for the members and everything else.</summary>
    public string? Part { get; init; }
}
/// <param name="Light">0..1 brightness, used by the 3D view.</param>
/// <param name="Colour">Red, green, blue as 0xRRGGBB, instead of the colour of the tone. Used for FEM results.</param>
public sealed record Polygon(IReadOnlyList<Pt> Points, Tone Fill, Stroke Stroke, double Light = 1, int? Colour = null) : Primitive;
public sealed record Line(Pt A, Pt B, Stroke Stroke) : Primitive;
public sealed record Circle(Pt Centre, double Radius, Tone Fill, Stroke Stroke) : Primitive;
/// <param name="Anchor">-1 text starts at the point, 0 centred, 1 ends at the point.</param>
/// <param name="Size">Text height in drawing units.</param>
public sealed record Label(Pt At, string Text, int Anchor, double Size, bool Vertical = false, bool Fail = false) : Primitive;

/// <summary>A picture that fills the rectangle from Low to High. Pixels row by row from the top left, as 0xRRGGBB.</summary>
public sealed record Picture(Pt Low, Pt High, int Width, int Height, int[] Rgb) : Primitive;

/// <summary>One drawing view in mm, y up. Draw the primitives in order.</summary>
public sealed record View(string Title, IReadOnlyList<Primitive> Primitives, double MinX, double MinY, double MaxX, double MaxY)
{
    /// <summary>Only the shapes, fitted to them.</summary>
    public View WithoutText()
    {
        var shapes = Primitives.Where(p => p is Polygon or Line { Stroke: not Stroke.Dimension } or Circle { Stroke: not Stroke.Dimension }).ToList();
        var points = shapes.SelectMany(p => p is Polygon g ? g.Points : p is Circle c ? new[] { new Pt(c.Centre.X - c.Radius, c.Centre.Y - c.Radius), new Pt(c.Centre.X + c.Radius, c.Centre.Y + c.Radius) } : new Pt[0]).ToList();
        return points.Count == 0 ? this : this with { Primitives = shapes, MinX = points.Min(p => p.X), MaxX = points.Max(p => p.X), MinY = points.Min(p => p.Y), MaxY = points.Max(p => p.Y) };
    }

    /// <summary>The same view without some parts. It keeps its size, so that nothing moves when a part is added.</summary>
    public View Without(ISet<string> parts) => parts.Count == 0 ? this : this with { Primitives = Primitives.Where(p => p.Part is null || !parts.Contains(p.Part)).ToList() };
}

/// <summary>Collects primitives and keeps the extents.</summary>
public sealed class ViewBuilder
{
    private readonly List<Primitive> _items = new();
    private double _x0 = double.MaxValue, _y0 = double.MaxValue, _x1 = double.MinValue, _y1 = double.MinValue;
    /// <summary>The part that what is added next belongs to.</summary>
    public string? Part { get; set; }
    /// <summary>Text height, mm.</summary>
    public double Text { get; set; } = 14;

    /// <summary>Turns what is added next upside down: y becomes this height minus y. Text stays readable.</summary>
    public double? Mirror { get; set; }

    /// <summary>Turns what is added next about the origin, degrees counterclockwise. Text stays level.</summary>
    public double Turn { get; set; }
    /// <summary>Mirrors what is added next left to right: x becomes this sum minus x.</summary>
    public double? Flip { get; set; }
    /// <summary>Moves what is added next.</summary>
    public (double X, double Y) Shift { get; set; }

    private Primitive Turned(Primitive p)
    {
        double a = Turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        Pt M(Pt q)
        {
            if (Flip is { } f) q = new(f - q.X, q.Y);
            if (Turn != 0) q = new(q.X * cos - q.Y * sin, q.X * sin + q.Y * cos);
            return new(q.X + Shift.X, (Mirror is { } h ? h - q.Y : q.Y) + Shift.Y);
        }
        return Mirror is null && Flip is null && Turn == 0 && Shift == (0, 0) ? p : p switch
        {
            Polygon g => g with { Points = g.Points.Select(M).ToList() },
            Line l => l with { A = M(l.A), B = M(l.B) },
            Circle c => c with { Centre = M(c.Centre) },
            Label t => t with { At = M(t.At) },
            _ => p,
        };
    }

    public void Add(Primitive p)
    {
        p = Turned(p);
        if (Part != null) p = p with { Part = Part };
        _items.Add(p);
        switch (p)
        {
            case Polygon g: foreach (var q in g.Points) Grow(q.X, q.Y); break;
            case Picture i: Grow(i.Low.X, i.Low.Y); Grow(i.High.X, i.High.Y); break;
            case Line l: Grow(l.A.X, l.A.Y); Grow(l.B.X, l.B.Y); break;
            case Circle c: Grow(c.Centre.X - c.Radius, c.Centre.Y - c.Radius); Grow(c.Centre.X + c.Radius, c.Centre.Y + c.Radius); break;
            case Label t:
                double w = 0.56 * t.Size * t.Text.Length, from = t.Anchor < 0 ? 0 : t.Anchor > 0 ? -w : -w / 2;
                if (t.Vertical) { Grow(t.At.X - t.Size, t.At.Y + from); Grow(t.At.X + t.Size, t.At.Y + from + w); }
                else { Grow(t.At.X + from, t.At.Y - t.Size); Grow(t.At.X + from + w, t.At.Y + t.Size); }
                break;
        }
    }

    private void Grow(double x, double y)
    { _x0 = Math.Min(_x0, x); _y0 = Math.Min(_y0, y); _x1 = Math.Max(_x1, x); _y1 = Math.Max(_y1, y); }

    public void Rect(double x0, double y0, double x1, double y1, Tone fill, Stroke stroke = Stroke.Solid) =>
        Add(new Polygon(new[] { new Pt(x0, y0), new Pt(x1, y0), new Pt(x1, y1), new Pt(x0, y1) }, fill, stroke));
    public void Poly(Tone fill, Stroke stroke, params Pt[] points) => Add(new Polygon(points, fill, stroke));
    public void Line(double x0, double y0, double x1, double y1, Stroke s) => Add(new Line(new Pt(x0, y0), new Pt(x1, y1), s));

    /// <summary>Horizontal dimension at height y, with extension lines from fromY.</summary>
    public void DimH(double x0, double x1, double y, double fromY, string text)
    {
        double t = Text / 3, gap = Math.Sign(y - fromY) * t;
        Line(x0, fromY + gap, x0, y + gap, Stroke.Dimension); Line(x1, fromY + gap, x1, y + gap, Stroke.Dimension);
        Line(x0, y, x1, y, Stroke.Dimension);
        foreach (double x in new[] { x0, x1 }) Line(x - t, y - t, x + t, y + t, Stroke.Dimension);
        Add(new Label(new Pt((x0 + x1) / 2, y + (Mirror is null ? 0.75 : -0.75) * Text), text, 0, Text));
    }

    /// <summary>Vertical dimension at position x, with extension lines from fromX.</summary>
    public void DimV(double y0, double y1, double x, double fromX, string text)
    {
        double t = Text / 3, gap = Math.Sign(x - fromX) * t;
        Line(fromX + gap, y0, x + gap, y0, Stroke.Dimension); Line(fromX + gap, y1, x + gap, y1, Stroke.Dimension);
        Line(x, y0, x, y1, Stroke.Dimension);
        foreach (double y in new[] { y0, y1 }) Line(x - t, y - t, x + t, y + t, Stroke.Dimension);
        Add(new Label(new Pt(x - Text * 0.75, (y0 + y1) / 2), text, 0, Text, Vertical: true));
    }

    /// <summary>Text with a line pointing at a part.</summary>
    public void Leader(double atX, double atY, double textX, double textY, string text, bool fail = false)
    {
        bool right = textX >= atX;
        Line(atX, atY, textX, textY, Stroke.Dimension);
        Add(new Circle(new Pt(atX, atY), Text / 7, Tone.None, Stroke.Dimension));
        Add(new Label(new Pt(textX + (right ? 1 : -1) * Text / 3, textY), text, right ? -1 : 1, Text, Fail: fail));
    }

    public View Build(string title) => new(title, _items, _x0, _y0, _x1, _y1);
}
