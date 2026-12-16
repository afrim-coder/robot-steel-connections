using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Drawing;
using SteelConnections.Fem;

namespace SteelConnections.RobotApp;

/// <summary>
/// Draws the flat views and the 3D view. Double-click one to enlarge it, drag the 3D view to turn it. A click on a
/// part selects it.
/// </summary>
public sealed class DrawingPanel : Control
{
    private static readonly Dictionary<Tone, Color> Fills = new()
    {
        [Tone.Paper] = Color.White, [Tone.Beam] = Color.FromArgb(196, 212, 230), [Tone.Plate] = Color.FromArgb(250, 214, 140), [Tone.Column] = Color.FromArgb(190, 200, 190),
        [Tone.Stiffener] = Color.FromArgb(150, 200, 160), [Tone.Bolt] = Color.FromArgb(95, 105, 120), [Tone.Weld] = Color.FromArgb(235, 130, 40),
        [Tone.Concrete] = Color.FromArgb(222, 222, 218), [Tone.Grout] = Color.FromArgb(198, 192, 180), [Tone.Fail] = Color.FromArgb(235, 75, 65),
    };

    private ConnectionDesign? _design;
    private bool _fitOnly, _complete = true;
    private ISet<string> _hidden = new HashSet<string>();
    private string? _selected;
    /// <summary>Show only the first so many flat views. For a small preview.</summary>
    public int MostFlat { get; set; } = 9;
    /// <summary>Shapes only, no sizes or names. They do not fit in a small preview.</summary>
    public bool NoText { get; set; }
    /// <summary>Key of the part under the mouse click, or null for a member. Not raised beside the drawing.</summary>
    public event Action<string?>? PartClicked;
    private string _hint = "";
    private IReadOnlyList<Core.Drawing.View> _flat = new Core.Drawing.View[0];
    private double _yaw = 35, _pitch = 18;
    private int _enlarged = -1;
    private Point? _drag;
    private CapPlateFemResult? _fem;
    private FemMap _map;
    private double _scale;
    private bool _smooth = true;

    public DrawingPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Dock = DockStyle.Fill;
    }

    /// <param name="fitOnly">Not calculated: show in red only what does not fit, not what is too weak.</param>
    /// <param name="hidden">Parts that are not there. While some are missing nothing is red.</param>
    /// <param name="hint">Text to show when there is no connection to draw.</param>
    public void ShowDesign(ConnectionDesign? design, bool fitOnly, bool complete, ISet<string> hidden, string hint)
    {
        (_design, _fitOnly, _complete, _hidden, _hint) = (design, fitOnly, complete, hidden, hint);
        int before = _flat.Count;
        _flat = design is null ? new Core.Drawing.View[0] : Draw(() => design.Views().Take(MostFlat)).Select(v => v.Without(hidden)).Select(v => NoText ? v.WithoutText() : v).ToList();
        if (_flat.Count != before) _enlarged = -1;
        Invalidate();
    }

    private T Draw<T>(Func<T> draw) => _complete ? FailedParts.Draw(_fitOnly, draw) : FailedParts.DrawPlain(draw);

    /// <summary>Shows this part in another colour.</summary>
    public void Select(string? part) { if (_selected != part) { _selected = part; Invalidate(); } }

    /// <summary>Number of the 3D view: it comes after the flat ones.</summary>
    private int Solid => _flat.Count;

    /// <summary>Shows FEM results instead of the plain 3D view; null goes back to the plain one.</summary>
    public void ShowFem(CapPlateFemResult? fem, FemMap map, double scale, bool smooth)
    {
        if (fem != null && _fem is null) _enlarged = Solid;   // new results: show them large
        else if (fem is null && _fem != null) _enlarged = -1;
        (_fem, _map, _scale, _smooth) = (fem, map, scale, smooth);
        Invalidate();
    }

    private ((CapPlateFemResult, FemMap, double, double, double, int, bool, bool) For, Core.Drawing.View View)? _drawn;
    private Core.Drawing.View View3D(Rectangle cell)
    {
        if (_fem is null) return Draw(() => _design!.View3D(_yaw, _pitch)).Without(_hidden);
        var key = (_fem, _map, _yaw, _pitch, _scale, Math.Max(cell.Width, 200), _drag != null, _smooth);
        if (_drawn?.For != key) _drawn = (key, FemPlot.Create(_fem, _map, _yaw, _pitch, _scale, key.Item6, key.Item7, _smooth));
        return _drawn!.Value.View;
    }

    private Rectangle Cell(int i)
    {
        if (_enlarged >= 0) return i == _enlarged ? ClientRectangle : Rectangle.Empty;
        int columns = Solid > 3 ? 3 : 2, w = Width / columns, h = Height / (Solid / columns + 1);
        return new Rectangle(i % columns * w, i / columns * h, i == Solid ? Width - i % columns * w : w, h);   // the last one fills its row
    }

    private int CellAt(Point p) => Enumerable.Range(0, Solid + 1).FirstOrDefault(i => Cell(i).Contains(p));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_design is null)
        {
            TextRenderer.DrawText(e.Graphics, _hint, Font, ClientRectangle, Color.FromArgb(110, 116, 125), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        for (int i = 0; i <= Solid; i++)
        {
            var cell = Cell(i);
            if (cell.Width < 40 || cell.Height < 40) continue;
            Render(e.Graphics, i < Solid ? _flat[i] : View3D(cell), cell, Font, _selected);
            e.Graphics.DrawRectangle(Pens.Gainsboro, cell.X, cell.Y, cell.Width - 1, cell.Height - 1);
        }
    }

    private Point _down;
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); _down = e.Location; if (CellAt(e.Location) == Solid) _drag = e.Location; }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && Math.Abs(e.X - _down.X) + Math.Abs(e.Y - _down.Y) < 5) SelectAt(e.Location);
        if (_drag != null && _fem != null) Invalidate();
        _drag = null;
    }
    private void SelectAt(Point p)
    {
        int i = CellAt(p);
        var cell = Cell(i);
        if (_design is null || (i == Solid && _fem != null) || !cell.Contains(p)) return;
        if (PartAt(i < Solid ? _flat[i] : View3D(cell), cell, Font, p) is { Hit: true } at) PartClicked?.Invoke(at.Part);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = CellAt(e.Location) == Solid ? Cursors.SizeAll : Cursors.Default;
        if (_drag is not { } from) return;
        _yaw -= (e.X - from.X) * 0.5;
        _pitch = Math.Max(-85, Math.Min(85, _pitch + (e.Y - from.Y) * 0.5));
        _drag = e.Location;
        Invalidate();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        _enlarged = _enlarged >= 0 ? -1 : CellAt(e.Location);
        _drag = null;
        Invalidate();
    }

    /// <summary>Scale and origin of a view that fills a rectangle, keeping its proportions.</summary>
    private static (double K, double X, double Y) Place(Core.Drawing.View v, Rectangle cell, Font font)
    {
        using var bold = new Font(font, FontStyle.Bold);
        float top = bold.Height + 8, pad = 8;
        double w = v.MaxX - v.MinX, h = v.MaxY - v.MinY, k = Math.Min((cell.Width - 2 * pad) / w, (cell.Height - top - pad) / h);
        return (k, cell.X + (cell.Width - w * k) / 2 - v.MinX * k, cell.Y + top + (cell.Height - top - pad + h * k) / 2 + v.MinY * k);
    }

    /// <summary>The part that is drawn on top at this point. Thin parts count from a few pixels away, if nothing else is there.</summary>
    internal static (bool Hit, string? Part) PartAt(Core.Drawing.View v, Rectangle cell, Font font, Point at)
    {
        var (k, ox, oy) = Place(v, cell, font);
        if (k <= 0) return (false, null);
        var p = new Pt((at.X - ox) / k, (oy - at.Y) / k);
        double near = 4 / k;
        (bool, string?)? solid = null, close = null;
        foreach (var item in v.Primitives)   // the last one is on top
            switch (item)
            {
                case Polygon { Fill: not Tone.None } g when Inside(g.Points, p): solid = (true, g.Part); break;
                case Circle { Fill: not Tone.None } c when Far(c.Centre, p) <= c.Radius + near: solid = (true, c.Part); break;
                case Core.Drawing.Label { Part: not null } t:
                    double w = 0.56 * t.Size * t.Text.Length, x = t.Vertical ? p.Y - t.At.Y : p.X - t.At.X, y = t.Vertical ? p.X - t.At.X : p.Y - t.At.Y, from = t.Anchor < 0 ? 0 : t.Anchor > 0 ? -w : -w / 2;
                    if (x >= from && x <= from + w && Math.Abs(y) <= 0.8 * t.Size) solid = (true, t.Part);
                    break;
                case Polygon { Part: not null } g when g.Points.Where((a, i) => Distance(a, g.Points[(i + 1) % g.Points.Count], p) < near).Any(): close = (true, g.Part); break;
                case Line { Part: not null, Stroke: not Stroke.Dimension } l when Distance(l.A, l.B, p) < near: close = (true, l.Part); break;
            }
        return (solid is { Item2: null } ? close ?? solid : solid ?? close) ?? (false, null);
    }
    private static double Far(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double Distance(Pt a, Pt b, Pt p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, t = l < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l));
        return Far(new Pt(a.X + t * dx, a.Y + t * dy), p);
    }
    private static bool Inside(IReadOnlyList<Pt> ring, Pt p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if (ring[i].Y > p.Y != ring[j].Y > p.Y && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
        return inside;
    }

    private static readonly Color Chosen = Color.FromArgb(0, 120, 215);
    /// <summary>Draws one view to fit a rectangle.</summary>
    /// <param name="selected">This part gets a blue colour.</param>
    internal static void Render(Graphics g, Core.Drawing.View v, Rectangle cell, Font font, string? selected = null)
    {
        using var bold = new Font(font, FontStyle.Bold);
        g.DrawString(v.Title, bold, Brushes.Black, cell.X + 6, cell.Y + 4);
        var (k, ox, oy) = Place(v, cell, font);
        if (k <= 0) return;
        PointF P(Pt p) => new((float)(ox + p.X * k), (float)(oy - p.Y * k));

        using var solid = new Pen(Color.FromArgb(45, 50, 60), 1f);
        using var hidden = new Pen(Color.FromArgb(90, 95, 105), 1f) { DashStyle = DashStyle.Dash };
        using var centre = new Pen(Color.FromArgb(130, 130, 130), 1f) { DashStyle = DashStyle.DashDot };
        using var dim = new Pen(Color.FromArgb(60, 90, 160), 1f);
        using var fail = new Pen(Color.FromArgb(200, 20, 20), 2f);
        using var chosen = new Pen(Chosen, 2f);
        bool mine = false;
        Color Fill(Color c) => mine ? Color.FromArgb((c.R + 2 * Chosen.R) / 3, (c.G + 2 * Chosen.G) / 3, (c.B + 2 * Chosen.B) / 3) : c;
        Pen? For(Stroke s) => mine && s is (Stroke.Solid or Stroke.Hidden) ? chosen : s switch { Stroke.Solid => solid, Stroke.Hidden => hidden, Stroke.Centre => centre, Stroke.Dimension => dim, Stroke.Fail => fail, _ => null };

        foreach (var item in v.Primitives)
        {
            mine = selected != null && item.Part == selected;
            switch (item)
            {
                case Polygon p:
                    var pts = p.Points.Select(P).ToArray();
                    if (p.Fill != Tone.None || p.Colour != null)
                    {
                        var c = p.Colour is { } rgb ? Color.FromArgb(255, Color.FromArgb(rgb)) : Fill(Fills[p.Fill]);
                        using var brush = new SolidBrush(Color.FromArgb((int)(c.R * p.Light), (int)(c.G * p.Light), (int)(c.B * p.Light)));
                        g.FillPolygon(brush, pts);
                        if (p.Stroke == Stroke.None) { using var seam = new Pen(brush, 1f); g.DrawPolygon(seam, pts); }
                    }
                    if (For(p.Stroke) is { } edge) g.DrawPolygon(edge, pts);
                    break;
                case Picture i:
                    using (var image = new Bitmap(i.Width, i.Height, PixelFormat.Format32bppRgb))
                    {
                        var data = image.LockBits(new Rectangle(0, 0, i.Width, i.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                        System.Runtime.InteropServices.Marshal.Copy(i.Rgb, 0, data.Scan0, i.Rgb.Length);
                        image.UnlockBits(data);
                        PointF from = P(new Pt(i.Low.X, i.High.Y)), to = P(new Pt(i.High.X, i.Low.Y));
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(image, from.X, from.Y, to.X - from.X, to.Y - from.Y);
                    }
                    break;
                case Line l when For(l.Stroke) is { } linePen:
                    g.DrawLine(linePen, P(l.A), P(l.B));
                    break;
                case Circle c:
                    var m = P(c.Centre);
                    float r = (float)(c.Radius * k);
                    if (c.Fill != Tone.None) { using var brush = new SolidBrush(Fill(Fills[c.Fill])); g.FillEllipse(brush, m.X - r, m.Y - r, 2 * r, 2 * r); }
                    if (For(c.Stroke) is { } ring) g.DrawEllipse(ring, m.X - r, m.Y - r, 2 * r, 2 * r);
                    break;
                case Core.Drawing.Label t:
                    using (var f = new Font(font.FontFamily, (float)Math.Max(10, t.Size * k), FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var format = new StringFormat(StringFormat.GenericTypographic)
                    { Alignment = t.Anchor < 0 ? StringAlignment.Near : t.Anchor > 0 ? StringAlignment.Far : StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        var state = g.Save();
                        var at = P(t.At);
                        g.TranslateTransform(at.X, at.Y);
                        if (t.Vertical) g.RotateTransform(-90);
                        g.DrawString(t.Text, f, t.Fail ? Brushes.Firebrick : mine ? Brushes.Blue : Brushes.Black, 0, 0, format);
                        g.Restore(state);
                    }
                    break;
            }
        }
    }
}
