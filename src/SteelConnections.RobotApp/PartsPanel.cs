using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SteelConnections.Core.Parts;

namespace SteelConnections.RobotApp;

/// <summary>The list of parts beside the drawing: what is there, and in red what is still missing.</summary>
public sealed class PartsPanel : Panel
{
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, HeaderStyle = ColumnHeaderStyle.None, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, ShowItemToolTips = true };
    private readonly Button _delete = Small("Delete"), _up = Small("Up"), _down = Small("Down");
    private bool _filling;

    /// <summary>The user selected a part, or null for nothing.</summary>
    public event Action<ConnectionPart?>? Selected;
    /// <summary>The user wants a part that is missing.</summary>
    public event Action<PartSlot>? Wanted;
    public event Action? DeleteClicked;
    public event Action<int>? MoveClicked;

    public PartsPanel()
    {
        Dock = DockStyle.Left;
        Width = 250;
        BackColor = SystemColors.Window;
        _list.Columns.Add("", 200);
        var head = new Label { Text = "Parts", Dock = DockStyle.Top, Height = 26, Padding = new Padding(6, 6, 0, 0), BackColor = Color.FromArgb(240, 242, 245), ForeColor = Ribbon.Ink };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, Padding = new Padding(3), BackColor = Color.FromArgb(240, 242, 245) };
        buttons.Controls.AddRange(new Control[] { _delete, _up, _down });
        Controls.AddRange(new Control[] { _list, buttons, head });
        _list.SelectedIndexChanged += (_, _) => { if (!_filling && _list.SelectedItems.Count > 0) Selected?.Invoke(_list.SelectedItems[0].Tag as ConnectionPart); Enable(); };
        _list.ItemActivate += (_, _) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is PartSlot s) Wanted?.Invoke(s); };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && _delete.Enabled) DeleteClicked?.Invoke(); };
        _list.Resize += (_, _) => _list.Columns[0].Width = Math.Max(60, _list.ClientSize.Width - 2);
        _delete.Click += (_, _) => DeleteClicked?.Invoke();
        _up.Click += (_, _) => MoveClicked?.Invoke(-1);
        _down.Click += (_, _) => MoveClicked?.Invoke(1);
        Enable();
    }
    private static Button Small(string text) => new() { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.System, Margin = new Padding(2) };

    public void Fill(NodeReport report, ConnectionPart? selected)
    {
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        if (report.Found is { } found)
        {
            Add("Members", new ConnectionPart(PartSlot.Members, "", new System.Collections.Generic.Dictionary<string, object>()), SystemColors.ControlText, "The beams and columns at this node, and what is assumed about them.");
            foreach (var p in report.Parts.Where(p => !p.IsMembers))
            {
                bool used = !found.Unused.Contains(p);
                Add(found.NameOf(p) + (used ? "" : " (not used)"), p, used ? SystemColors.ControlText : SystemColors.GrayText, used ? found.NameOf(p) : "Not included in the calculation");
            }
            if (report.HasParts)
                foreach (var s in found.Missing) Add("Missing: " + char.ToLower(s.Name[0]) + s.Name.Substring(1), s, Color.Firebrick, "Double-click to add");
        }
        foreach (ListViewItem i in _list.Items)
            if (selected != null && i.Tag is ConnectionPart p && p.SamePlace(selected)) i.Selected = true;
        _list.EndUpdate();
        _filling = false;
        Enable();
    }
    private void Add(string text, object tag, Color color, string tip) => _list.Items.Add(new ListViewItem(text) { Tag = tag, ForeColor = color, ToolTipText = tip });

    private void Enable() => _delete.Enabled = _up.Enabled = _down.Enabled = _list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is ConnectionPart { IsMembers: false };
}
