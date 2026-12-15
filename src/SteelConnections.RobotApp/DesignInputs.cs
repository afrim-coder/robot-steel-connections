using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;

namespace SteelConnections.RobotApp;

/// <summary>Input fields for the connection. Raises Edited with the new geometry on every change.</summary>
public sealed class DesignInputs : Panel
{
    public event Action<CapPlateGeometry>? Edited;
    public event Action? ResetClicked;

    private static readonly SteelGrade[] Grades = { SteelGrade.S235, SteelGrade.S275, SteelGrade.S355, SteelGrade.S420, SteelGrade.S460 };
    private readonly TableLayoutPanel _rows = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6, 4, 6, 4) };
    private readonly ComboBox _bolt = List(BoltSize.All.Select(b => b.Name)), _boltGrade = List(new[] { "4.6", "5.6", "8.8", "10.9" });
    private readonly ComboBox _plateGrade = List(Grades.Select(g => g.Name));
    private readonly NumericUpDown _p = Number(20, 1000, 5), _g = Number(20, 1000, 5), _tp = Number(4, 80, 1), _lp = Number(50, 1500, 5), _bp = Number(50, 1000, 5),
        _a = Number(3, 20, 1), _bs = Number(20, 500, 5), _ts = Number(4, 60, 1), _as = Number(3, 20, 1);
    private readonly CheckBox _stiff = new() { Text = "Web stiffeners", AutoSize = true }, _contact = new() { Text = "Column end machined for full contact", AutoSize = true };
    private double _snipe = 20;
    private bool _loading;

    public DesignInputs()
    {
        AutoScroll = true;
        Dock = DockStyle.Left;
        Width = 250;
        Heading("Bolts (4)");
        Row("Size", _bolt); Row("Grade", _boltGrade); Row("Along the beam, p", _p); Row("Across the beam, g", _g);
        Heading("Cap plate");
        Row("Length along beam", _lp); Row("Width", _bp); Row("Thickness", _tp); Row("Steel", _plateGrade);
        Heading("Column weld");
        Row("Throat a", _a); Wide(_contact);
        Heading("Stiffeners in the beam");
        Wide(_stiff); Row("Width", _bs); Row("Thickness", _ts); Row("Weld throat a", _as);
        var reset = new Button { Text = "Reset to proposed design", AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        reset.Click += (_, _) => ResetClicked?.Invoke();
        Wide(reset);
        Controls.Add(_rows);

        foreach (var c in new[] { _bolt, _boltGrade, _plateGrade }) c.SelectedIndexChanged += (_, _) => Changed();
        foreach (var n in new[] { _p, _g, _tp, _lp, _bp, _a, _bs, _ts, _as }) n.ValueChanged += (_, _) => Changed();
        foreach (var c in new[] { _stiff, _contact }) c.CheckedChanged += (_, _) => Changed();
    }

    public void Fill(CapPlateDesign d)
    {
        _loading = true;
        var (g, b) = (d.Geometry, d.Members.Beam);
        _bolt.SelectedItem = g.Bolt.Name; _boltGrade.SelectedItem = g.BoltGrade.Name; _plateGrade.SelectedItem = g.PlateSteel.Name;
        Set(_p, g.P); Set(_g, g.G); Set(_tp, g.Tp); Set(_lp, g.Lp); Set(_bp, g.Bp); Set(_a, g.ColumnWeldThroat);
        _contact.Checked = g.ContactBearing;
        _stiff.Checked = g.Stiffeners is not null;
        _snipe = g.Stiffeners?.Snipe ?? Math.Ceiling((b.R + 5) / 5) * 5;
        Set(_bs, g.Stiffeners?.Bs ?? Math.Floor(((b.B - b.Tw) / 2 - 5) / 5) * 5);
        Set(_ts, g.Stiffeners?.Ts ?? 10); Set(_as, g.StiffenerWeldThroat);
        EnableStiffeners();
        _loading = false;
    }

    private CapPlateGeometry Read() => new(
        (double)_tp.Value, (double)_lp.Value, (double)_bp.Value, Grades[_plateGrade.SelectedIndex],
        BoltSize.Get((string)_bolt.SelectedItem!), BoltGrade.Parse((string)_boltGrade.SelectedItem!), (double)_p.Value, (double)_g.Value,
        (double)_a.Value, _stiff.Checked ? new BearingStiffenerPair((double)_bs.Value, (double)_ts.Value, _snipe) : null,
        (double)_as.Value, _contact.Checked);

    private void Changed()
    {
        if (_loading) return;
        EnableStiffeners();
        Edited?.Invoke(Read());
    }

    private void EnableStiffeners() { foreach (var n in new[] { _bs, _ts, _as }) n.Enabled = _stiff.Checked; }
    private static void Set(NumericUpDown n, double v) => n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)v));

    private void Heading(string text) => Wide(new Label { Text = text, AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold), Margin = new Padding(3, 8, 3, 2) });
    private void Wide(Control c) { _rows.Controls.Add(c); _rows.SetColumnSpan(c, 2); }
    private void Row(string label, Control c)
    {
        _rows.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
        _rows.Controls.Add(c);
    }
    private static ComboBox List(System.Collections.Generic.IEnumerable<string> items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        c.Items.AddRange(items.Cast<object>().ToArray());
        return c;
    }
    private static NumericUpDown Number(int min, int max, int step) =>
        new() { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = 0, Width = 80, TextAlign = HorizontalAlignment.Right };
}
