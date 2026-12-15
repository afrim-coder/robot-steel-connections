using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SteelConnections.RobotApp;

/// <summary>Stays open beside Robot. Shows the connection design and the end forces at the selected node.</summary>
public sealed class NodeForcesForm : Form
{
    public const string FormName = "SteelConnections.NodeForces";

    private readonly Func<NodeReport> _read;
    private readonly Label _title = TextLine(SystemColors.ControlText);
    private readonly Label _warnings = TextLine(Color.Firebrick);
    private readonly Label _design = TextLine(SystemColors.ControlText);
    private readonly DataGridView _checks = Table();
    private readonly DataGridView _forces = Table();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage _checksPage = new("Design checks");
    private readonly TabPage _forcesPage = new("Forces at node");
    private NodeReport _report = NodeReport.Problem("");

    public NodeForcesForm(Func<NodeReport> read)
    {
        _read = read;
        Name = FormName;
        Text = "Steel connection design (EN 1993-1-8)";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1100, 640);
        MinimumSize = new Size(600, 400);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;

        foreach (string h in NodeReport.CheckColumns) _checks.Columns.Add(h, h);
        foreach (int i in new[] { 1, 2, 4 }) AlignRight(_checks, i);
        foreach (string h in new[] { "Bar", "End", "Section", "Material", "Combination", "N (kN)", "Vy (kN)", "Vz (kN)", "Mx (kNm)", "My (kNm)", "Mz (kNm)" })
            _forces.Columns.Add(h, h);
        for (int i = 5; i < 11; i++) AlignRight(_forces, i);
        _checksPage.Controls.Add(_checks);
        _forcesPage.Controls.Add(_forces);
        _tabs.TabPages.AddRange(new[] { _checksPage, _forcesPage });

        var refresh = new Button { Text = "Read selected node", AutoSize = true };
        refresh.Click += (_, _) => Reload();
        var copy = new Button { Text = "Copy everything", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(_report.ToText());
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(5) };
        buttons.Controls.AddRange(new Control[] { refresh, copy, close });

        // Docking runs from the last control to the first, so the title ends up at the top.
        Controls.AddRange(new Control[] { _tabs, _design, _warnings, _title, buttons });
        Resize += (_, _) => WrapText();
        Reload();
        WrapText();
    }

    private void Reload()
    {
        _report = _read();
        _title.Text = _report.Node is null ? "Nothing to show" : $"Node {_report.Node}. {_report.JointText()}";
        Set(_warnings, string.Join(Environment.NewLine, new[] { _report.BeamWarning() }.Concat(_report.Warnings).Where(w => w != "")));
        Set(_design, _report.DesignText());

        _checks.Rows.Clear();
        foreach (var (cells, passes) in _report.CheckRows())
        {
            int i = _checks.Rows.Add(cells.Cast<object>().ToArray());
            if (!passes) _checks.Rows[i].DefaultCellStyle.ForeColor = Color.Firebrick;
        }
        _checks.ClearSelection();

        _forces.Rows.Clear();
        foreach (var r in _report.Rows)
            _forces.Rows.Add(new object[] { r.Bar, r.End, r.Section, r.Material, r.Forces.CaseName }.Concat(NodeReport.Values(r.Forces)).ToArray());
        _forces.ClearSelection();
        _tabs.SelectedTab = _report.Design is null ? _forcesPage : _checksPage;
    }

    private void WrapText()
    {
        foreach (var l in new[] { _title, _warnings, _design }) l.MaximumSize = new Size(ClientSize.Width, 0);
    }

    private static void Set(Label l, string text) { l.Text = text; l.Visible = text != ""; }
    private static void AlignRight(DataGridView g, int column) =>
        g.Columns[column].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
    private static Label TextLine(Color color) => new() { Dock = DockStyle.Top, AutoSize = true, ForeColor = color, Padding = new Padding(8, 5, 8, 3) };
    private static DataGridView Table() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, BackgroundColor = SystemColors.Window,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
    };
}
