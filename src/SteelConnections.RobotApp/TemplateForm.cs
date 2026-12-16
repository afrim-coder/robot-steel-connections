using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Connections;

namespace SteelConnections.RobotApp;

/// <summary>List of all Advance Steel templates by category, with what is calculated and what fits the node on screen.</summary>
public sealed class TemplateForm : Form
{
    private readonly NodeReport _report;
    private readonly TextBox _search = new() { Width = 220 };
    private readonly CheckBox _calculated = new() { Text = "Only calculated", AutoSize = true };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, ShowItemToolTips = true };
    private readonly Label _text = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 58, Padding = new Padding(10, 8, 10, 4) };
    private readonly Button _ok = new() { Text = "Use this template", AutoSize = true, DialogResult = DialogResult.OK }, _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

    public Template? Chosen => _list.SelectedItems.Count == 0 ? null : (Template)_list.SelectedItems[0].Tag;

    public TemplateForm(NodeReport report)
    {
        _report = report;
        Text = "Advance Steel templates";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1040, 640);
        MinimumSize = new Size(640, 400);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        _list.Columns.Add("Template", 330); _list.Columns.Add("Calculation", 440); _list.Columns.Add("At this node", 230);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 4) };
        _calculated.Margin = new Padding(16, 6, 3, 3);
        top.Controls.AddRange(new Control[] { new Label { Text = "Search", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, _search, _calculated });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { _cancel, _ok });
        Controls.AddRange(new Control[] { _list, _text, buttons, top });
        (AcceptButton, CancelButton) = (_ok, _cancel);

        _search.TextChanged += (_, _) => Fill();
        _calculated.CheckedChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => ShowText();
        _list.DoubleClick += (_, _) => { if (Chosen != null) DialogResult = DialogResult.OK; };
        Fill();
    }

    private void Fill()
    {
        var words = _search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var shown = Templates.All.Where(t => (!_calculated.Checked || t.Type != null) && words.All(w => (t.Name + " " + t.Category).IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToList();
        _list.BeginUpdate();
        _list.Items.Clear(); _list.Groups.Clear();
        foreach (var category in shown.GroupBy(t => t.Category))
        {
            var group = new ListViewGroup($"{category.Key} ({category.Count()})");
            _list.Groups.Add(group);
            foreach (var t in category)
            {
                var item = new ListViewItem(new[] { t.Name, t.Calculation, _report.TemplateAtNode(t) }, group) { Tag = t, ToolTipText = _report.TemplateAtNode(t), UseItemStyleForSubItems = true };
                if (t.Type is null) item.ForeColor = SystemColors.GrayText; else if (_report.CaseFor(t) != null) item.ForeColor = Color.DarkGreen;
                _list.Items.Add(item);
            }
        }
        _list.EndUpdate();
        ShowText();
    }

    private void ShowText()
    {
        _ok.Enabled = Chosen != null;
        _text.Text = Chosen is not { } t ? $"{Templates.All.Count} templates, {Templates.All.Count(x => x.Type != null)} with a calculation here. Green: fits the node on screen."
            : t.Type is null ? $"{t.Name}: NOT CALCULATED. This program has no calculation for it yet." : $"{t.Name}: {t.Calculation}. At this node: {_report.TemplateAtNode(t)}.";
        _text.ForeColor = Chosen is { Type: null } ? Color.Firebrick : SystemColors.ControlText;
    }
}
