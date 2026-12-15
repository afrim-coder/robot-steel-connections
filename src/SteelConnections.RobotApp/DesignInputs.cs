using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;

namespace SteelConnections.RobotApp;

/// <summary>Ribbon groups with the input fields for the connection. Raises Edited with the new geometry on every change.</summary>
public sealed class DesignInputs
{
    public event Action<CapPlateGeometry>? Edited;

    private static readonly SteelGrade[] Grades = { SteelGrade.S235, SteelGrade.S275, SteelGrade.S355, SteelGrade.S420, SteelGrade.S460 };
    private readonly ComboBox _bolt = List(BoltSize.All.Select(b => b.Name)), _boltGrade = List(new[] { "4.6", "5.6", "8.8", "10.9" });
    private readonly ComboBox _plateGrade = List(Grades.Select(g => g.Name));
    private readonly NumericUpDown _p = Number(20, 1000, 5), _g = Number(20, 1000, 5), _tp = Number(4, 80, 1), _lp = Number(50, 1500, 5), _bp = Number(50, 1000, 5),
        _a = Number(3, 20, 1), _bs = Number(20, 500, 5), _ts = Number(4, 60, 1), _as = Number(3, 20, 1);
    private readonly CheckBox _stiff = new() { Text = "Use stiffeners", AutoSize = true }, _contact = new() { Text = "Column end machined", AutoSize = true };
    private double _snipe = 20;
    private bool _loading;

    public RibbonGroup Bolts { get; }
    public RibbonGroup Plate { get; }
    public RibbonGroup Welds { get; }
    public RibbonGroup Stiffeners { get; }

    public DesignInputs()
    {
        Bolts = new RibbonGroup("Bolts (4), mm").Field("Size", _bolt).Field("Grade", _boltGrade).Wide(Hint("p along beam, g across"))
            .Field("p", _p).Field("g", _g).Done();
        Plate = new RibbonGroup("Cap plate, mm").Field("Length", _lp).Field("Width", _bp).Field("Thickness", _tp).Field("Steel", _plateGrade).Done();
        Welds = new RibbonGroup("Column weld, mm").Field("Throat a", _a).Wide(_contact).Done();
        Stiffeners = new RibbonGroup("Beam stiffeners, mm").Wide(_stiff).Field("Width", _bs).Field("Thickness", _ts).Field("Weld a", _as).Done();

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

    private static Label Hint(string text) => new() { Text = text, AutoSize = true };
    private static ComboBox List(System.Collections.Generic.IEnumerable<string> items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 62 };
        c.Items.AddRange(items.Cast<object>().ToArray());
        return c;
    }
    private static NumericUpDown Number(int min, int max, int step) =>
        new() { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = 0, Width = 62, TextAlign = HorizontalAlignment.Right };
}
