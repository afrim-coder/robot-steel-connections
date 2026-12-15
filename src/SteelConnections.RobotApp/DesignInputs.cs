using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Connections;

namespace SteelConnections.RobotApp;

/// <summary>
/// Ribbon groups with the input fields of the connection on screen. The connection type says which
/// fields there are. Raises Edited with all values on every change.
/// </summary>
public sealed class DesignInputs
{
    public event Action<IReadOnlyDictionary<string, object>>? Edited;

    private readonly Dictionary<string, Control> _inputs = new();
    private IReadOnlyList<InputField> _fields = new InputField[0];
    private bool _loading;

    public IReadOnlyList<RibbonGroup> Groups { get; private set; } = new RibbonGroup[0];

    /// <summary>Shows the fields with their values. Returns true if the groups are new and must be put in the ribbon.</summary>
    public bool Fill(IReadOnlyList<InputField> fields)
    {
        bool rebuild = !fields.Select(f => (f.Group, f.Key, f.Label)).SequenceEqual(_fields.Select(f => (f.Group, f.Key, f.Label)));
        _fields = fields;
        if (rebuild) Build();
        _loading = true;
        foreach (var f in fields.Where(f => f.Key != ""))
            switch (_inputs[f.Key])
            {
                case NumericUpDown n: n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)(double)f.Value!)); break;
                case CheckBox c: c.Checked = (bool)f.Value!; break;
                case ComboBox l: l.SelectedItem = f.Value; break;
            }
        _loading = false;
        Enable();
        return rebuild;
    }

    private void Build()
    {
        _inputs.Clear();
        Groups = _fields.GroupBy(f => f.Group).Select(fields =>
        {
            var group = new RibbonGroup(fields.Key);
            foreach (var f in fields)
            {
                if (f.Key == "") { group.Wide(new Label { Text = f.Label, AutoSize = true }); continue; }
                var input = _inputs[f.Key] = Create(f);
                if (input is CheckBox) group.Wide(input); else group.Field(f.Label, input);
            }
            return group.Done();
        }).ToList();
    }

    private Control Create(InputField f)
    {
        switch (f.Value)
        {
            case bool:
                var check = new CheckBox { Text = f.Label, AutoSize = true };
                check.CheckedChanged += (_, _) => Changed();
                return check;
            case string:
                var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 68 };
                list.Items.AddRange(f.Options!.Cast<object>().ToArray());
                list.SelectedIndexChanged += (_, _) => Changed();
                return list;
            default:
                var number = new NumericUpDown { Minimum = (decimal)f.Min, Maximum = (decimal)f.Max, Increment = (decimal)f.Step, Width = 62, TextAlign = HorizontalAlignment.Right };
                number.ValueChanged += (_, _) => Changed();
                return number;
        }
    }

    private void Changed()
    {
        if (_loading) return;
        Enable();
        Edited?.Invoke(_inputs.ToDictionary(p => p.Key, p => p.Value switch
        {
            NumericUpDown n => (object)(double)n.Value,
            CheckBox c => c.Checked,
            var list => ((ComboBox)list).SelectedItem,
        }));
    }

    private void Enable()
    {
        foreach (var f in _fields.Where(f => f.EnabledBy != null))
            _inputs[f.Key].Enabled = ((CheckBox)_inputs[f.EnabledBy!.TrimStart('!')]).Checked != f.EnabledBy!.StartsWith("!");
    }
}
