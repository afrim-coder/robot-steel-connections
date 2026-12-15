using System;
using System.Drawing;
using System.Windows.Forms;

namespace SteelConnections.RobotApp;

/// <summary>Stays open beside Robot and shows the bars and ULS end forces at the selected node.</summary>
public sealed class NodeForcesForm : Form
{
    public const string FormName = "SteelConnections.NodeForces";

    private readonly Func<NodeReport> _read;
    private readonly Label _title = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 2) };
    private readonly Label _warnings = new() { Dock = DockStyle.Top, AutoSize = true, ForeColor = Color.Firebrick, Padding = new Padding(8, 2, 8, 4) };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, BackgroundColor = SystemColors.Window,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
    };
    private NodeReport _report = NodeReport.Problem("");

    public NodeForcesForm(Func<NodeReport> read)
    {
        _read = read;
        Name = FormName;
        Text = "Steel connections: forces at node";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(900, 360);
        MinimumSize = new Size(500, 240);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;

        foreach (string h in new[] { "Bar", "End", "Section", "Material", "Combination" }) _grid.Columns.Add(h, h);
        foreach (string h in new[] { "N (kN)", "Vy (kN)", "Vz (kN)", "Mx (kNm)", "My (kNm)", "Mz (kNm)" })
            _grid.Columns[_grid.Columns.Add(h, h)].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;

        var refresh = new Button { Text = "Read selected node", AutoSize = true };
        refresh.Click += (_, _) => Reload();
        var copy = new Button { Text = "Copy table", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(_report.ToText());
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(5) };
        buttons.Controls.AddRange(new Control[] { refresh, copy, close });

        // Docking runs from the last control to the first, so the title ends up at the top.
        Controls.AddRange(new Control[] { _grid, _warnings, _title, buttons });
        Reload();
    }

    private void Reload()
    {
        _report = _read();
        _title.Text = _report.Node is null
            ? "No forces to show"
            : (_report.JointText() + Environment.NewLine + $"Node {_report.Node}: ULS end forces, N positive in tension. Forces only, no connection checks yet.").Trim();
        _warnings.Text = string.Join(Environment.NewLine, _report.Warnings);
        _warnings.Visible = _report.Warnings.Count > 0;
        _grid.Rows.Clear();
        foreach (var r in _report.Rows)
        {
            string[] v = NodeReport.Values(r.Forces);
            _grid.Rows.Add(r.Bar, r.End, r.Section, r.Material, r.Forces.CaseName, v[0], v[1], v[2], v[3], v[4], v[5]);
        }
        _grid.ClearSelection();
    }
}
