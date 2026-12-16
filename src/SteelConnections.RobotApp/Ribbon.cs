using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SteelConnections.RobotApp;

/// <summary>Ribbon in Robot's light grey style: tabs on top, groups with a caption below.</summary>
public sealed class Ribbon : Panel
{
    internal static readonly Color Light = Color.FromArgb(250, 250, 250), Dark = Color.FromArgb(226, 227, 229),
        Edge = Color.FromArgb(190, 192, 195), TabBar = Color.FromArgb(206, 208, 211), Ink = Color.FromArgb(50, 52, 56);

    private readonly FlowLayoutPanel _tabs = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = TabBar, Padding = new Padding(6, 3, 0, 0) };
    private readonly List<(Label Tab, FlowLayoutPanel Page)> _pages = new();

    public Ribbon()
    {
        Dock = DockStyle.Top;
        AutoSize = true;
        Controls.Add(_tabs);
    }

    /// <summary>The height follows the page on screen, which can need a second row of groups in a narrow window.</summary>
    public override Size GetPreferredSize(Size proposed)
    {
        int width = Parent?.ClientSize.Width ?? Width;
        var page = _pages.Select(p => p.Page).FirstOrDefault(p => p.Visible) ?? _pages.Select(p => p.Page).FirstOrDefault();
        return new Size(width, _tabs.PreferredSize.Height + (page?.GetPreferredSize(new Size(width, 0)).Height ?? 0));
    }

    /// <summary>Returns the panel that holds the groups, so they can be changed later.</summary>
    public Control AddPage(string title, params RibbonGroup[] groups)
    {
        int index = _pages.Count;
        var tab = new Label { Text = title, AutoSize = true, Padding = new Padding(12, 4, 12, 4), Margin = new Padding(0, 0, 2, 0), ForeColor = Ink, Cursor = Cursors.Hand };
        tab.Click += (_, _) => Select(index);
        var page = new Page();
        page.Controls.AddRange(groups);
        _tabs.Controls.Add(tab);
        _pages.Add((tab, page));
        Controls.Add(page);
        page.BringToFront();   // docked after, so below, the tabs
        Select(0);
        return page;
    }

    public void Select(int index)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Page.Visible = i == index;
            _pages[i].Tab.BackColor = i == index ? Light : TabBar;
        }
    }

    private sealed class Page : FlowLayoutPanel
    {
        public Page() { Dock = DockStyle.Top; AutoSize = true; WrapContents = true; DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width < 1 || Height < 1) return;
            using var b = new LinearGradientBrush(ClientRectangle, Light, Dark, LinearGradientMode.Vertical);
            e.Graphics.FillRectangle(b, ClientRectangle);
            using var p = new Pen(Edge);
            e.Graphics.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }
}

/// <summary>One ribbon group. Small fields fill columns of three rows, buttons take the full height.</summary>
public sealed class RibbonGroup : TableLayoutPanel
{
    private const int FieldRows = 3;
    private int _column, _row;

    public RibbonGroup(string caption)
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.Transparent;
        Margin = new Padding(0);
        Padding = new Padding(5, 3, 6, 1);
        for (int i = 0; i < FieldRows; i++) RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _caption = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.None, ForeColor = Color.FromArgb(105, 108, 113), BackColor = Color.Transparent, Margin = new Padding(0, 1, 0, 1) };
    }
    private readonly Label _caption;

    public RibbonGroup Field(string label, Control input)
    {
        Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Ribbon.Ink, BackColor = Color.Transparent, Margin = new Padding(2, 0, 2, 0) }, _column, _row);
        input.Anchor = AnchorStyles.Left;
        input.Margin = new Padding(0, 1, 6, 1);
        Controls.Add(input, _column + 1, _row);
        return Next();
    }

    public RibbonGroup Wide(Control c)
    {
        c.Anchor = AnchorStyles.Left;
        if (c is not ComboBox) { c.BackColor = Color.Transparent; c.ForeColor = Ribbon.Ink; }
        c.Margin = new Padding(2, 1, 6, 1);
        Controls.Add(c, _column, _row);
        SetColumnSpan(c, 2);
        return Next();
    }

    public RibbonGroup Big(Button b)
    {
        if (_row > 0) { _row = 0; _column += 2; }
        Controls.Add(b, _column, 0);
        SetColumnSpan(b, 2);
        SetRowSpan(b, FieldRows);
        _column += 2;
        return this;
    }

    /// <summary>Call last: puts the caption under everything.</summary>
    public RibbonGroup Done()
    {
        int columns = _row > 0 ? _column + 2 : _column;
        Controls.Add(_caption, 0, FieldRows);
        SetColumnSpan(_caption, Math.Max(1, columns));
        return this;
    }

    private RibbonGroup Next()
    {
        if (++_row == FieldRows) { _row = 0; _column += 2; }
        return this;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Ribbon.Edge);
        e.Graphics.DrawLine(p, Width - 1, 4, Width - 1, Height - 5);
    }

    public static Button Button(string text, Image icon, Action click)
    {
        var b = new Button
        {
            Text = text, Image = icon, TextImageRelation = TextImageRelation.ImageAboveText, FlatStyle = FlatStyle.Flat, AutoSize = true, MinimumSize = new Size(62, 78),
            BackColor = Color.Transparent, ForeColor = Ribbon.Ink, Margin = new Padding(1), UseMnemonic = false, TextAlign = ContentAlignment.BottomCenter, ImageAlign = ContentAlignment.TopCenter,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(205, 224, 242);
        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(175, 205, 232);
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>Small icons, drawn in code so there are no image files to ship.</summary>
internal static class Icons
{
    private static Bitmap Draw(Action<Graphics> draw)
    {
        var b = new Bitmap(32, 32);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        draw(g);
        return b;
    }
    private static readonly Color Blue = Color.FromArgb(40, 105, 175), Grey = Color.FromArgb(110, 116, 125), Red = Color.FromArgb(200, 45, 40);

    public static Bitmap Node => Draw(g =>
    {
        using var p = new Pen(Grey, 3);
        g.DrawLine(p, 3, 11, 29, 11); g.DrawLine(p, 16, 11, 16, 30);
        g.FillEllipse(Brushes.White, 10, 5, 12, 12);
        using var r = new Pen(Red, 2.5f);
        g.DrawEllipse(r, 10, 5, 12, 12);
    });
    public static Bitmap Plate => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var b = new SolidBrush(Color.FromArgb(250, 214, 140));
        var plate = new[] { new Point(4, 20), new Point(20, 24), new Point(28, 12), new Point(12, 8) };
        g.FillPolygon(b, plate); g.DrawPolygon(p, plate);
        g.DrawLines(p, new[] { new Point(4, 20), new Point(4, 24), new Point(20, 28), new Point(28, 16), new Point(28, 12) }); g.DrawLine(p, 20, 24, 20, 28);
    });
    public static Bitmap Bolt => Draw(g =>
    {
        using var b = new SolidBrush(Color.FromArgb(95, 105, 120));
        g.FillRectangle(b, 8, 4, 16, 7); g.FillRectangle(b, 12, 11, 8, 18); g.FillRectangle(b, 9, 19, 14, 6);
    });
    public static Bitmap Weld => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var steel = new SolidBrush(Color.FromArgb(196, 212, 230)); using var b = new SolidBrush(Color.FromArgb(235, 130, 40));
        g.FillRectangle(steel, 3, 22, 26, 6); g.DrawRectangle(p, 3, 22, 26, 6); g.FillRectangle(steel, 12, 4, 6, 18); g.DrawRectangle(p, 12, 4, 6, 18);
        g.FillPolygon(b, new[] { new Point(18, 13), new Point(18, 22), new Point(27, 22) }); g.FillPolygon(b, new[] { new Point(12, 13), new Point(12, 22), new Point(3, 22) });
    });
    public static Bitmap Stiffener => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var steel = new SolidBrush(Color.FromArgb(196, 212, 230)); using var b = new SolidBrush(Color.FromArgb(150, 200, 160));
        foreach (int y in new[] { 4, 24 }) { g.FillRectangle(steel, 3, y, 26, 4); g.DrawRectangle(p, 3, y, 26, 4); }
        g.FillRectangle(b, 12, 8, 8, 16); g.DrawRectangle(p, 12, 8, 8, 16);
    });
    public static Bitmap Cut => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var steel = new SolidBrush(Color.FromArgb(196, 212, 230)); using var r = new Pen(Red, 1.8f) { DashStyle = DashStyle.Dash };
        var beam = new[] { new Point(3, 14), new Point(14, 14), new Point(14, 6), new Point(29, 6), new Point(29, 28), new Point(3, 28) };
        g.FillPolygon(steel, beam); g.DrawPolygon(p, beam);
        g.DrawRectangle(r, 3, 6, 11, 8);
    });
    public static Bitmap Bare => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var steel = new SolidBrush(Color.FromArgb(196, 212, 230));
        g.FillRectangle(steel, 3, 5, 26, 9); g.DrawRectangle(p, 3, 5, 26, 9); g.FillRectangle(steel, 12, 17, 8, 13); g.DrawRectangle(p, 12, 17, 8, 13);
    });
    public static Bitmap Reset => Draw(g =>
    {
        using var p = new Pen(Blue, 3) { CustomEndCap = new AdjustableArrowCap(3, 3) };
        g.DrawArc(p, 6, 6, 20, 20, 20, -290);
    });
    public static Bitmap Calculate => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var b = new SolidBrush(Blue);
        g.FillRectangle(Brushes.White, 6, 2, 20, 28); g.DrawRectangle(p, 6, 2, 20, 28);
        g.FillRectangle(b, 9, 5, 14, 6);
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) g.FillRectangle(i == 2 && j == 2 ? Brushes.OrangeRed : Brushes.DimGray, 9 + 5 * i, 14 + 5 * j, 4, 4);
    });
    public static Bitmap Fem => Draw(g =>
    {
        var colours = new[] { Color.FromArgb(50, 90, 200), Color.FromArgb(50, 185, 190), Color.FromArgb(245, 205, 60), Color.FromArgb(220, 60, 45) };
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
            {
                using var b = new SolidBrush(colours[Math.Min(3, Math.Max(0, i + (j > 1 ? -1 : 0)))]);
                g.FillRectangle(b, 3 + i * 6.5f, 3 + j * 6.5f, 6, 6);
            }
    });
    public static Bitmap Save => Draw(g =>
    {
        using var b = new SolidBrush(Blue);
        g.FillRectangle(b, 4, 4, 24, 24);
        g.FillRectangle(Brushes.White, 9, 4, 14, 9); g.FillRectangle(b, 17, 5, 4, 6);
        g.FillRectangle(Brushes.White, 8, 17, 16, 11);
    });
    public static Bitmap All => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f); using var b = new SolidBrush(Blue);
        for (int i = 0; i < 4; i++) { g.FillRectangle(b, 4, 4 + 7 * i, 5, 4); g.DrawLine(p, 12, 6 + 7 * i, 28, 6 + 7 * i); }
    });
    public static Bitmap Stop => Draw(g => { using var b = new SolidBrush(Red); g.FillRectangle(b, 7, 7, 18, 18); });
    public static Bitmap Pdf => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f);
        var page = new[] { new Point(6, 2), new Point(20, 2), new Point(26, 8), new Point(26, 30), new Point(6, 30) };
        g.FillPolygon(Brushes.White, page); g.DrawPolygon(p, page);
        using var b = new SolidBrush(Red);
        g.FillRectangle(b, 2, 14, 24, 10);
        using var f = new Font("Arial", 8, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString("PDF", f, Brushes.White, 5, 14.5f);
    });
    public static Bitmap Copy => Draw(g =>
    {
        using var p = new Pen(Grey, 1.5f);
        foreach (int d in new[] { 0, 7 }) { g.FillRectangle(Brushes.White, 5 + d, 4 + d, 15, 18); g.DrawRectangle(p, 5 + d, 4 + d, 15, 18); }
        using var q = new Pen(Blue, 1.5f);
        for (int i = 0; i < 3; i++) g.DrawLine(q, 15, 16 + 4 * i, 24, 16 + 4 * i);
    });
}
