using System;
using System.Drawing;
using System.IO;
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
    private readonly DesignInputs _inputs = new();
    private readonly DrawingPanel _drawing = new();
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new Size(1000, 600) };
    private readonly TabPage _checksPage = new("Connection");
    private readonly TabPage _forcesPage = new("Forces at node");
    private readonly Button _export = new() { Text = "Export PDF report...", AutoSize = true };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(6, 0, 0, 0) };
    private NodeReport _report = NodeReport.Problem("");

    public NodeForcesForm(Func<NodeReport> read)
    {
        _read = read;
        Name = FormName;
        Text = "Steel connection design (EN 1993-1-8)";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        var screen = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(1280, screen.Width - 60), Math.Min(960, screen.Height - 60));
        MinimumSize = new Size(700, 500);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;

        foreach (string h in NodeReport.CheckColumns) _checks.Columns.Add(h, h);
        foreach (int i in new[] { 1, 2, 4 }) AlignRight(_checks, i);
        foreach (string h in new[] { "Bar", "End", "Section", "Material", "Combination", "N (kN)", "Vy (kN)", "Vz (kN)", "Mx (kNm)", "My (kNm)", "Mz (kNm)" })
            _forces.Columns.Add(h, h);
        for (int i = 5; i < 11; i++) AlignRight(_forces, i);
        _split.Panel1.Controls.AddRange(new Control[] { _drawing, _inputs });
        _split.Panel2.Controls.Add(_checks);
        _split.SplitterDistance = 400;
        _checksPage.Controls.Add(_split);
        _inputs.Edited += g => { _report.Check(g); ShowDesign(); };
        _inputs.ResetClicked += () =>
        {
            _report.ResetDesign();
            if (_report.Design != null) _inputs.Fill(_report.Design);
            ShowDesign();
        };
        _forcesPage.Controls.Add(_forces);
        _tabs.TabPages.AddRange(new[] { _checksPage, _forcesPage });

        var refresh = new Button { Text = "Read selected node", AutoSize = true };
        refresh.Click += (_, _) => Reload();
        var copy = new Button { Text = "Copy everything", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(_report.ToText());
        _export.Click += (_, _) => ExportPdf();
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(5) };
        buttons.Controls.AddRange(new Control[] { refresh, _export, copy, close, _status });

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
        _tabs.TabPages.Clear();
        _tabs.TabPages.AddRange(_report.Design is null ? new[] { _forcesPage } : new[] { _checksPage, _forcesPage });
        if (_report.Design != null) _inputs.Fill(_report.Design);
        ShowDesign();

        _forces.Rows.Clear();
        foreach (var r in _report.Rows)
            _forces.Rows.Add(new object[] { r.Bar, r.End, r.Section, r.Material, r.Forces.CaseName }.Concat(NodeReport.Values(r.Forces)).ToArray());
        _forces.ClearSelection();
    }

    /// <summary>Everything that changes when the user edits the connection.</summary>
    private void ShowDesign()
    {
        Set(_warnings, string.Join(Environment.NewLine, new[] { _report.BeamWarning() }.Concat(_report.Warnings).Where(w => w != "")));
        Set(_design, _report.DesignText());
        _design.ForeColor = _report.Design is { ConnectionPasses: false } ? Color.Firebrick : Color.DarkGreen;
        _drawing.ShowDesign(_report.Design);
        _export.Enabled = _report.Design != null;
        _status.Text = "";

        _checks.Rows.Clear();
        foreach (var (cells, passes) in _report.CheckRows())
        {
            int i = _checks.Rows.Add(cells.Cast<object>().ToArray());
            if (!passes) _checks.Rows[i].DefaultCellStyle.ForeColor = Color.Firebrick;
        }
        _checks.ClearSelection();
    }

    private void ExportPdf()
    {
        string folder = "";
        try { folder = Path.GetDirectoryName(_report.ModelFile) ?? ""; } catch (ArgumentException) { }
        using var dialog = new SaveFileDialog
        {
            Filter = "PDF file (*.pdf)|*.pdf", FileName = _report.PdfFileName(), RestoreDirectory = true,
            InitialDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            _report.ExportPdf(dialog.FileName);
            _status.ForeColor = Color.DarkGreen;
            _status.Text = "Saved: " + dialog.FileName;
            RunLog.Append("PDF saved: " + dialog.FileName);
        }
        catch (Exception ex)
        {
            _status.ForeColor = Color.Firebrick;
            _status.Text = ex is IOException or UnauthorizedAccessException
                ? "Not saved. Close the PDF if it is open, or choose another folder. " + ex.Message
                : "Not saved: " + ex.Message;
            RunLog.Append(ex.ToString());
            return;
        }
        finally { UseWaitCursor = false; }
        try { System.Diagnostics.Process.Start(dialog.FileName); }
        catch (System.ComponentModel.Win32Exception) { /* no PDF viewer: the file is saved anyway */ }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _split.SplitterDistance = (int)(_split.Height * 0.68);   // after scaling, so it holds on any screen
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); _checks.ClearSelection(); _forces.ClearSelection(); }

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
