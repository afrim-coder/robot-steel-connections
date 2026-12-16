using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Parts;

namespace SteelConnections.RobotApp;

/// <summary>List of all Advance Steel templates by category, with what is calculated and what fits the node on screen. Beside it a preview of the selected one.</summary>
public sealed class TemplateForm : Form
{
    private readonly NodeReport _report;
    private readonly TextBox _search = new() { Width = 220 };
    private readonly CheckBox _calculated = new() { Text = "Only calculated", AutoSize = true };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, ShowItemToolTips = true };
    private readonly Label _text = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 58, Padding = new Padding(10, 8, 10, 4) };
    private readonly Button _ok = new() { Text = "Use this template", AutoSize = true, DialogResult = DialogResult.OK }, _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

    private readonly Label _name = new() { Dock = DockStyle.Top, Height = 26, Padding = new Padding(8, 6, 4, 0), BackColor = SystemColors.Window, AutoEllipsis = true };
    private readonly Label _members = new() { Dock = DockStyle.Top, Height = 22, Padding = new Padding(8, 2, 4, 0), BackColor = SystemColors.Window, ForeColor = SystemColors.GrayText, AutoEllipsis = true };
    private readonly DrawingPanel _drawing = new() { Dock = DockStyle.Fill, MostFlat = 1, NoText = true };
    private readonly TextBox _about = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window };
    private readonly PictureBox _picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly TableLayoutPanel _preview = new() { ColumnCount = 1, RowCount = 3, BackColor = SystemColors.Window };

    public Template? Chosen => _list.SelectedItems.Count == 0 ? null : (Template)_list.SelectedItems[0].Tag;

    public TemplateForm(NodeReport report)
    {
        _report = report;
        Text = "Advance Steel templates";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1240, 720);
        MinimumSize = new Size(900, 480);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        _list.Columns.Add("Template", 290); _list.Columns.Add("At this node", 170); _list.Columns.Add("Calculation", 420);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 4) };
        _calculated.Margin = new Padding(16, 6, 3, 3);
        top.Controls.AddRange(new Control[] { new Label { Text = "Search", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, _search, _calculated });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { _cancel, _ok });
        _name.Font = new Font(Font, FontStyle.Bold);
        _preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var c in new Control[] { _drawing, _picture, _about }) { c.Margin = new Padding(4); _preview.Controls.Add(c, 0, _preview.RowStyles.Count); _preview.RowStyles.Add(new RowStyle(SizeType.Percent, 33)); }
        var side = new Panel { Dock = DockStyle.Right, Width = 560 };
        _preview.Dock = DockStyle.Fill;
        side.Controls.AddRange(new Control[] { _preview, _members, _name });
        Controls.AddRange(new Control[] { _list, new Splitter { Dock = DockStyle.Right, Width = 4 }, side, _text, buttons, top });
        FormClosed += (_, _) => _picture.Image?.Dispose();
        (AcceptButton, CancelButton) = (_ok, _cancel);

        _search.TextChanged += (_, _) => Fill();
        _calculated.CheckedChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => { ShowText(); ShowPreview(); };
        _list.DoubleClick += (_, _) => { if (_ok.Enabled) DialogResult = DialogResult.OK; };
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
                var item = new ListViewItem(new[] { t.Name, _report.TemplateAtNode(t), t.Calculation }, group) { Tag = t, ToolTipText = _report.TemplateAtNode(t), UseItemStyleForSubItems = true };
                if (t.Type is null) item.ForeColor = SystemColors.GrayText; else if (_report.CaseFor(t) != null) item.ForeColor = Color.DarkGreen;
                _list.Items.Add(item);
            }
        }
        _list.EndUpdate();
        ShowText();
        ShowPreview();
    }

    /// <summary>
    /// The connection as this program draws it, with the members of the node if it fits there and usual ones if not,
    /// and the picture and description of Advance Steel if that is on this computer.
    /// </summary>
    private void ShowPreview()
    {
        var old = _picture.Image;
        _picture.Image = Chosen is { } p ? AdvanceSteelPreviews.PictureOf(p.Id) : null;
        old?.Dispose();
        var here = Chosen is { } t ? _report.CaseFor(t) : null;
        var shown = here ?? (Chosen?.Type is { } type ? SampleJoints.For(type) : null);
        var parts = new List<string>();
        if (shown != null)
        {
            var d = shown.Verify(shown.StartSizes(NodeReport.Annex), NodeReport.Annex);
            var list = PartList.Of(shown, d.Geometry);
            var found = PartList.In(shown, list, NodeReport.Annex);
            parts.AddRange(list.Where(x => !x.IsMembers).Select(x => "  " + found.NameOf(x)));
            _drawing.ShowDesign(d, true, false, new HashSet<string>(), "");
        }
        _name.Text = Chosen?.Name ?? "Click a template to see it";
        _members.Text = here != null ? $"With the members at node {_report.Node} and starting sizes" : shown != null ? "An example with usual members. " + (_report.Cases.Count > 0 ? "It does not fit the node on screen." : "No node is read.") : Chosen != null ? "Picture only: no calculation here yet" : "";
        string theirs = Chosen is { } x2 ? AdvanceSteelPreviews.TextOf(x2.Id) : "";
        var text = new List<string>();
        if (parts.Count > 0) text.Add("This template adds:\n" + string.Join("\n", parts));
        if (Chosen is { } c2) text.Add($"Group: {c2.Category}");
        if (theirs != "") text.Add("From Advance Steel on this computer:\n" + theirs);
        else if (Chosen != null && !AdvanceSteelPreviews.Available) text.Add("Pictures come from Advance Steel, which was not found on this computer.");
        _about.Text = string.Join("\n\n", text).Replace("\r", "").Replace("\n", Environment.NewLine);
        _drawing.Visible = shown != null;
        _picture.Visible = _picture.Image != null;
        _preview.RowStyles[0].Height = shown is null ? 0 : 45;
        _preview.RowStyles[1].Height = _picture.Image is null ? 0 : shown is null ? 60 : 30;
        _preview.RowStyles[2].Height = shown is null && _picture.Image is null ? 100 : shown is null ? 40 : 25;
    }

    private void ShowText()
    {
        _ok.Enabled = Chosen is { } can && _report.CaseFor(can) != null;
        _text.Text = Chosen is not { } t ? $"{Templates.All.Count} templates, {Templates.All.Count(x => x.Type != null)} with a calculation here. Green: fits the node on screen."
            : t.Type is null ? $"{t.Name}: NOT CALCULATED. This program has no calculation for it yet." : $"{t.Name}: {t.Calculation}. At this node: {_report.TemplateAtNode(t)}.";
        _text.ForeColor = Chosen is { Type: null } ? Color.Firebrick : SystemColors.ControlText;
    }
}
