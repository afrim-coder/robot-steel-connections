using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Parts;
using SteelConnections.Fem;

namespace SteelConnections.RobotApp;

/// <summary>
/// Stays open beside Robot. Ribbon with all inputs on top, the connection on the left, the results on
/// the right. Work goes in steps: read a node, put parts on the bare members one by one, set their sizes,
/// calculate. The ribbon shows the sizes of the selected part. Only the Calculate button fills in results.
/// </summary>
public sealed class NodeForcesForm : Form
{
    public const string FormName = "SteelConnections.NodeForces";

    private readonly ConnectionModel _model;
    private readonly System.Windows.Forms.Timer _saving = new() { Interval = 700 }, _work = new() { Interval = 1 };
    private readonly DataGridView _all = Table();
    private readonly TabPage _allPage = new("All connections") { BackColor = SystemColors.Window };
    private readonly Label _allText = TextLine(SystemColors.ControlText), _saved = TextLine(Color.FromArgb(70, 76, 84));
    private readonly Queue<int> _queue = new();   // nodes still to calculate or to propose sizes for
    private readonly List<(NodeReport Report, double Mesh)> _done = new();
    private int _queued;
    private bool _proposing;
    private readonly List<Button> _allNodes = new();
    private Button _calculate = null!;
    private readonly Ribbon _ribbon = new();
    private readonly DesignInputs _inputs = new();
    private readonly RibbonGroup _typeGroup = new("Ready connections"), _partsGroup = new("Parts"), _calcGroup = new("Calculation"), _saveGroup = new("Model");
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
    private readonly Button _templates = new() { Text = "Templates...", Width = 145, FlatStyle = FlatStyle.System };
    private readonly PartsPanel _parts = new();
    private ConnectionPart? _selected;
    private readonly List<(Button Button, PartKind Kind)> _adds = new();
    private Button _startAgain = null!;
    private Control _page = null!;   // ribbon page that holds the input groups
    private bool _loading;
    private readonly DrawingPanel _drawing = new();
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Size = new Size(1200, 600), SplitterWidth = 6, BackColor = Color.FromArgb(206, 208, 211) };
    private readonly Label _title = TextLine(SystemColors.ControlText), _warnings = TextLine(Color.Firebrick), _design = TextLine(SystemColors.ControlText), _femText = TextLine(SystemColors.ControlText);
    private readonly DataGridView _checks = Table(), _forces = Table(), _fem = Table();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage _checksPage = new("Checks") { BackColor = SystemColors.Window }, _femPage = new("FEM results") { BackColor = SystemColors.Window },
        _forcesPage = new("Forces at node") { BackColor = SystemColors.Window };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
    private readonly List<Button> _exports = new(), _femExports = new(), _runs = new(), _stops = new();
    private readonly ComboBox _case = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly RadioButton _showDisplacement = new() { Text = "Displacement", AutoSize = true }, _showStress = new() { Text = "Stress", AutoSize = true, Checked = true },
        _showStrain = new() { Text = "Plastic strain", AutoSize = true };
    private readonly ComboBox _scale = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private readonly CheckBox _showFem = new() { Text = "Show FEM", AutoSize = true, Checked = true };
    private readonly CheckBox _smooth = new() { Text = "Smooth colours", AutoSize = true, Checked = true };
    private static readonly (string Name, double Size)[] Meshes = { ("Normal, 12 mm", 12), ("Fine, 10 mm", 10), ("Extra fine, 8 mm", 8), ("Preview, 15 mm", 15) };
    private readonly ComboBox _mesh = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 125 };
    private NodeReport _report = NodeReport.Problem("");
    private CancellationTokenSource? _running;

    public NodeForcesForm(ConnectionModel model)
    {
        _model = model;
        Name = FormName;
        Text = "Steel connection design (EN 1993-1-8)";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        var screen = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(1500, screen.Width - 60), Math.Min(900, screen.Height - 60));
        MinimumSize = new Size(800, 560);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;

        BuildRibbon();
        foreach (string h in NodeReport.CheckColumns) _checks.Columns.Add(h, h);
        foreach (int i in new[] { 1, 3, 4 }) AlignRight(_checks, i);
        foreach (string h in new[] { "FEM result", "Value", "Limit", "Result" }) _fem.Columns.Add(h, h);
        foreach (string h in new[] { "Bar", "End", "Section", "Material", "Combination", "N (kN)", "Vy (kN)", "Vz (kN)", "Mx (kNm)", "My (kNm)", "Mz (kNm)" })
            _forces.Columns.Add(h, h);
        for (int i = 5; i < 11; i++) AlignRight(_forces, i);

        foreach (string h in new[] { "Node", "Connection", "Result", "Used", "Most used check", "Calculated", "Sizes by", "Saved", "Sizes" }) _all.Columns.Add(h, h);
        AlignRight(_all, 0); AlignRight(_all, 3);
        foreach (DataGridViewColumn c in _all.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        _all.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Open((int)_all.Rows[e.RowIndex].Tag); };

        _checksPage.Controls.Add(_checks);
        _allPage.Controls.AddRange(new Control[] { _all, _allText });
        _femPage.Controls.AddRange(new Control[] { _fem, _femText });
        _forcesPage.Controls.Add(_forces);
        // Docking runs from the last control to the first, so the title ends up at the top.
        _split.Panel1.Controls.AddRange(new Control[] { _drawing, new Splitter { Dock = DockStyle.Left, Width = 4, BackColor = Color.FromArgb(206, 208, 211) }, _parts });
        _split.Panel2.BackColor = SystemColors.Window;
        _split.Panel2.Controls.AddRange(new Control[] { _tabs, _design, _warnings, _saved, _title });
        Controls.AddRange(new Control[] { _split, _status, _ribbon });

        _inputs.Edited += values => { StopFem(); _report.Change(values); ShowType(); SaveSoon(); };
        _parts.Selected += p => { _selected = p; ShowSelected(); };
        _parts.Wanted += AddPart;
        _parts.DeleteClicked += DeletePart;
        _parts.MoveClicked += way => { if (_selected is { } p) { _report.Move(p, way); ShowType(); SaveSoon(); } };
        _drawing.PartClicked += key => { _selected = key is null ? Members : _report.Parts.FirstOrDefault(p => p.Key == key); ShowSelected(); };
        _saving.Tick += (_, _) => SaveNow();
        _work.Tick += (_, _) => NextNode();
        _mesh.SelectedIndexChanged += (_, _) => { if (!_loading) SaveSoon(); };
        _type.SelectedIndexChanged += (_, _) => ChooseType();
        _split.Panel2.Resize += (_, _) => WrapText();
        FormClosing += (_, _) => { StopFem(); _work.Stop(); SaveNow(); };
        Reload();
        ListSaved();
        if (_report.Found is null && _all.Rows.Count > 0) _tabs.SelectedTab = _allPage;
        WrapText();
    }

    private void BuildRibbon()
    {
        Button Export() { var b = RibbonGroup.Button("Export PDF", Icons.Pdf, ExportReport); _exports.Add(b); return b; }
        Button ExportFem() { var b = RibbonGroup.Button("FEM report", Icons.Pdf, () => ExportPdf(_report.FemPdfFileName(), _report.ExportFemPdf)); b.Enabled = false; _femExports.Add(b); return b; }
        Button Run() { var b = RibbonGroup.Button("Run FEM", Icons.Fem, RunFem); _runs.Add(b); return b; }
        Button Stop() { var b = RibbonGroup.Button("Stop", Icons.Stop, StopFem); b.Enabled = false; _stops.Add(b); return b; }
        RibbonGroup Node() => new RibbonGroup("Node").Big(RibbonGroup.Button("Read node", Icons.Node, Reload)).Done();
        RibbonGroup All()
        {
            var calculate = RibbonGroup.Button("Calculate all", Icons.All, CalculateAll); _allNodes.Add(calculate);
            var propose = RibbonGroup.Button("Propose all", Icons.Node, ProposeAll); _allNodes.Add(propose);
            return new RibbonGroup("All nodes").Big(calculate).Big(propose).Done();
        }

        _scale.Items.AddRange(new object[] { "Auto", "× 1", "× 5", "× 10", "× 20", "× 50" });
        _scale.SelectedIndex = 0;
        _mesh.Items.AddRange(Meshes.Select(m => (object)m.Name).ToArray());
        _mesh.SelectedIndex = 0;
        _calculate = RibbonGroup.Button("Calculate", Icons.Calculate, Calculate);
        Button Part(string text, Bitmap icon, PartKind kind) { var b = RibbonGroup.Button(text, icon, () => { }); b.Click += (_, _) => AddClicked(b, kind); _adds.Add((b, kind)); return b; }
        _startAgain = RibbonGroup.Button("Start again", Icons.Bare, StartAgainClicked);
        // Calculate comes before the sizes, so that it keeps its place whatever the number of inputs.
        _page = _ribbon.AddPage("Connection", Node(), _partsGroup.Big(Part("Add plate", Icons.Plate, PartKind.Plate)).Big(Part("Add bolts", Icons.Bolt, PartKind.Bolts)).Big(Part("Add weld", Icons.Weld, PartKind.Weld))
                .Big(Part("Add stiffener", Icons.Stiffener, PartKind.Stiffener)).Big(Part("Add cut", Icons.Cut, PartKind.Cut)).Big(_startAgain).Done(),
            _typeGroup.Wide(_type).Wide(_templates).Done(),
            _calcGroup.Big(_calculate).Big(RibbonGroup.Button("Propose sizes", Icons.Reset, ProposeSizes)).Done(),
            _saveGroup.Big(RibbonGroup.Button("Save", Icons.Save, SaveClicked)).Done(),
            All());
        _ribbon.AddPage("FEM", Node(), new RibbonGroup("Calculation").Big(Run()).Big(Stop()).Done(),
            new RibbonGroup("Load combination").Wide(_case).Field("Mesh", _mesh).Done(),
            new RibbonGroup("Show in colour").Wide(_showStress).Wide(_showStrain).Wide(_showDisplacement).Wide(_showFem).Wide(_smooth).Done(),
            new RibbonGroup("Deformed shape").Field("Enlarge", _scale).Done());
        _ribbon.AddPage("Report",
            new RibbonGroup("PDF report").Big(Export()).Big(ExportFem()).Done(),
            new RibbonGroup("Clipboard").Big(RibbonGroup.Button("Copy", Icons.Copy, () => Clipboard.SetText(_report.ToText()))).Done(),
            new RibbonGroup("Saved with the model").Big(RibbonGroup.Button("Save", Icons.Save, SaveClicked)).Done());
        _templates.Click += (_, _) => PickTemplate();
        foreach (var r in new[] { _showDisplacement, _showStress, _showStrain }) r.CheckedChanged += (_, _) => { if (r.Checked) ShowFem(); };
        _showFem.CheckedChanged += (_, _) => ShowFem();
        _smooth.CheckedChanged += (_, _) => ShowFem();
        _scale.SelectedIndexChanged += (_, _) => ShowFem();
    }

    private void Reload()
    {
        SaveNow();
        Show(_model.ReadSelected());
    }

    /// <summary>Opens a node from the list. The selection in Robot stays as it is.</summary>
    private void Open(int node)
    {
        SaveNow();
        Show(_model.Read(node));
    }

    private void Show(NodeReport report)
    {
        StopFem();
        _report = report;
        _loading = true;
        if (Array.FindIndex(Meshes, m => m.Size == report.Saved?.FemMesh) is >= 0 and int mesh) _mesh.SelectedIndex = mesh;
        _type.Items.Clear();
        _type.Items.AddRange(_report.Cases.Select(c => (object)c.Name).ToArray());
        _loading = false;
        _selected = Members;
        ShowType();

        _forces.Rows.Clear();
        foreach (var r in _report.Rows)
            _forces.Rows.Add(new object[] { r.Bar, r.End, r.Section, r.Material, r.Forces.CaseName }.Concat(NodeReport.Values(r.Forces)).ToArray());
        _forces.ClearSelection();
        _tabs.SelectedTab = _forcesPage;
        SaveNow();
    }

    private void ChooseType()
    {
        if (_loading || _type.SelectedIndex < 0) return;
        Choose(_report.Cases[_type.SelectedIndex]);
    }

    /// <summary>Puts the standard parts of this connection on the members.</summary>
    private void Choose(ConnectionCase c)
    {
        StopFem();
        _report.Choose(c);
        _selected = _report.Parts.FirstOrDefault(p => !p.IsMembers) ?? Members;
        ShowType();
        SaveSoon();
    }

    // ---- parts

    /// <summary>Stands for the members in the list. They have no part of their own until the user changes something about them.</summary>
    private static readonly ConnectionPart Members = new(PartSlot.Members, "", new Dictionary<string, object>());

    /// <summary>Adds the part if only one can be meant. Otherwise a menu shows what can be added, and why the rest cannot.</summary>
    private void AddClicked(Button button, PartKind kind)
    {
        var options = _report.Options(kind);
        var free = options.Where(o => o.Why == "" && !o.There).ToList();
        var here = free.Where(o => _selected != null && o.Slot.On.Contains(_selected.Key)).ToList();   // on the selected plate
        // The part that the text beside the drawing asks for, such as "Header plate needs: bolts through the web of beam 18"
        var asked = _report.Found?.Missing.Where(m => free.Any(o => (o.Slot.Key, o.Slot.Host) == (m.Key, m.Host))).ToList() ?? new List<PartSlot>();
        if (asked.Count == 1) { AddPart(asked[0]); return; }
        if ((here.Count == 1 ? here : free) is { Count: 1 } one) { AddPart(one[0].Slot); return; }
        var menu = new ContextMenuStrip();
        foreach (var o in options)
        {
            var item = new ToolStripMenuItem(o.There ? o.Slot.Name + " (is there)" : o.Why == "" ? o.Slot.Name : $"{o.Slot.Name}: {o.Why}") { Enabled = o.There || o.Why == "", Checked = o.There };
            item.Click += (_, _) => AddPart(o.Slot);
            menu.Items.Add(item);
        }
        if (options.Count == 0) menu.Items.Add(new ToolStripMenuItem("None for the members at this node") { Enabled = false });
        menu.Closed += (_, _) => { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)menu.Dispose); };   // the window can close with the menu open
        menu.Show(button, new Point(0, button.Height));
    }

    /// <summary>Adds this part, or selects it if it is there already.</summary>
    private void AddPart(PartSlot slot)
    {
        if (_report.Parts.FirstOrDefault(slot.Fits) is { } there) { _selected = there; ShowSelected(); return; }
        StopFem();
        _selected = _report.Add(slot);
        ShowType();
        SaveSoon();
    }

    private void DeletePart()
    {
        if (_selected is not { IsMembers: false } p) return;
        StopFem();
        _report.Delete(p);
        _selected = Members;
        ShowType();
        SaveSoon();
    }

    private void StartAgainClicked()
    {
        if (MessageBox.Show(this, $"Remove all parts at node {_report.Node} and start again with the bare members?" + (_report.Saved is null ? "" : " The saved connection of this node is removed too."), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) StartAgain();
    }
    private void StartAgain()
    {
        StopFem();
        _report.StartAgain();
        _selected = Members;
        ShowType();
        SaveNow();
    }

    /// <summary>Everything that changes when another part is selected.</summary>
    private void ShowSelected()
    {
        _parts.Fill(_report, _selected);
        _drawing.Select(_selected is { IsMembers: false } p ? p.Key : null);
        FillInputs();
    }

    private void PickTemplate()
    {
        using var form = new TemplateForm(_report);
        if (form.ShowDialog(this) == DialogResult.OK && form.Chosen is { } t) Use(t);
    }

    /// <summary>Puts the parts of this template on the members, if it fits here.</summary>
    private void Use(Template t)
    {
        if (_report.CaseFor(t) is { } c) Choose(c);
    }

    /// <summary>Everything that changes with the node or the parts.</summary>
    private void ShowType()
    {
        _title.Text = _report.Node is null ? "Nothing to show" : $"Node {_report.Node}. {_report.JointText()}";
        _loading = true;
        _type.SelectedIndex = _report.HasParts ? _report.Cases.ToList().IndexOf(_report.Found!.Case) : -1;
        _loading = false;
        _selected = _selected is { IsMembers: false } was ? _report.Parts.FirstOrDefault(p => p.SamePlace(was)) ?? Members : Members;
        ShowSelected();
        foreach (var g in new[] { _calcGroup, _saveGroup }) g.Enabled = _report.HasParts;
        _type.Enabled = _partsGroup.Enabled = _report.Cases.Count > 0;
        _startAgain.Enabled = _report.HasParts || (_report.KeepSaved && _report.Cases.Count > 0);
        foreach (var (b, _) in _adds) b.BackColor = Color.Transparent;
        if (_report.Found is { Complete: false } next && _report.Cases.Count > 0)   // the next step
        {
            var kind = _report.HasParts ? next.Missing[0].Kind : PartKind.Plate;
            _adds.First(a => a.Kind == kind).Button.BackColor = NextStep;
        }
        if (!_report.CaseNames.SequenceEqual(_case.Items.Cast<string>()))
        {
            _case.Items.Clear();
            _case.Items.AddRange(_report.CaseNames.Cast<object>().ToArray());
            if (_case.Items.Count > 0) _case.SelectedItem = _report.GoverningCase;
        }
        ShowDesign();
    }

    private void FillInputs()
    {
        var old = _inputs.Groups;
        if (!_inputs.Fill(_report.Found is { } found && _selected is { } part ? found.Fields(part) : new InputField[0])) return;
        _page.SuspendLayout();
        foreach (var g in old) g.Dispose();   // also takes it off the page
        int at = _page.Controls.GetChildIndex(_calcGroup);
        foreach (var g in _inputs.Groups) { _page.Controls.Add(g); _page.Controls.SetChildIndex(g, ++at); }
        _page.ResumeLayout();
    }

    private void ProposeSizes()
    {
        StopFem();
        _report.ProposeSizes();
        ShowType();
        SaveSoon();
    }

    private void Calculate()
    {
        if (_report.Design is null) { if (_report.HasParts) Status(_report.Found!.Needs + ".", true); return; }
        _report.Calculate();
        ShowDesign();
        if (_running is null && _report.Fem is null && _case.Items.Count > 0) _case.SelectedItem = _report.GoverningCase;
        _tabs.SelectedTab = _checksPage;
        SaveNow();
    }

    // ---- saved connections

    private void SaveSoon() { _saving.Stop(); _saving.Start(); }

    private void SaveNow()
    {
        _saving.Stop();
        _model.Save(new[] { (_report, Meshes[_mesh.SelectedIndex].Size) });
        ShowSaved();
        if (_report.Node is not { } node || _report.Found is null) return;
        if (_report.Saved != null && _report.HasParts) ListRow(node, _report.ListCells(node));
        else if (_report.Saved is null && _model.Problem == "" && _all.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => (int)r.Tag == node) is { } gone) { _all.Rows.Remove(gone); ListText(); }
    }

    private void SaveClicked()
    {
        _report.Accept();
        SaveNow();
        ShowDesign();
        if (_model.Problem == "" && _report.Saved != null) Status($"Node {_report.Node} is saved with the model.", false);
    }

    private void ShowSaved()
    {
        Set(_saved, _model.Problem != "" ? "NOT SAVED. " + _model.Problem : string.Join(" ", new[] { _report.SavedText(), _model.Notice }.Where(x => x != "")));
        _saved.ForeColor = _model.Problem != "" ? Color.Firebrick : Color.FromArgb(70, 76, 84);
    }

    /// <summary>Lists what is in the file, with the result of the last calculation.</summary>
    private void ListSaved()
    {
        var saved = _model.AllSaved();
        ShowSaved();
        _all.Rows.Clear();
        foreach (var s in saved) ListRow(s.Node, NodeReport.ListCells(s));
        _all.ClearSelection();
        ListText();
    }

    /// <summary>Calculates every saved connection with the forces that are in Robot now. The sizes stay as they are.</summary>
    private void CalculateAll()
    {
        SaveNow();
        ListSaved();
        _tabs.SelectedTab = _allPage;
        Work(_all.Rows.Cast<DataGridViewRow>().Select(r => (int)r.Tag).ToList(), false);
    }

    /// <summary>Proposes a connection at every node that has none saved, and saves them. They are not calculated yet.</summary>
    private void ProposeAll()
    {
        SaveNow();
        var have = new HashSet<int>(_model.AllSaved().Select(s => s.Node));
        if (_model.Problem != "") { ShowSaved(); return; }
        _tabs.SelectedTab = _allPage;
        Work(_model.Nodes().Where(n => !have.Contains(n)), true);
    }

    /// <summary>One node per tick of the timer, so that the window and Robot keep working.</summary>
    private void Work(IEnumerable<int> nodes, bool propose)
    {
        _queue.Clear(); _done.Clear();
        foreach (int n in nodes) _queue.Enqueue(n);
        (_queued, _proposing) = (_queue.Count, propose);
        foreach (var b in _allNodes) b.Enabled = _queue.Count == 0;
        if (_queue.Count == 0) ListText(); else _work.Start();
    }

    private void NextNode()
    {
        _work.Stop();
        if (_queue.Count > 0)
        {
            int node = _queue.Dequeue();
            Set(_allText, $"{(_proposing ? "Proposing sizes for" : "Calculating")} node {node}, {_queued - _queue.Count} of {_queued}...");
            var report = _model.Read(node, log: false);
            if (IsDisposed) return;
            if (_proposing) report.ProposeBest(); else report.Calculate();
            if (report.HasParts) _done.Add((report, report.Saved?.FemMesh ?? Meshes[0].Size));
            else if (!_proposing) ListRow(node, report.ListCells(node));
            if (_queue.Count > 0) { _work.Start(); return; }
        }
        _model.Save(_done);
        NodeReport? shown = null;   // the node on screen, read again
        foreach (var (report, _) in _done.Where(d => d.Report.Saved != null))
        {
            ListRow(report.Node!.Value, report.ListCells(report.Node.Value));
            if (report.Node != _report.Node || !report.Saved!.SameSizes(_report.Saved)) continue;
            _report.WasSaved(report.Saved);
            if (_running is null && _report.Fem is null) shown = report;
        }
        _done.Clear();
        if (shown != null)
        {
            var tab = _tabs.SelectedTab;
            Show(shown);
            _tabs.SelectedTab = tab;
        }
        else ShowDesign();
        foreach (var b in _allNodes) b.Enabled = true;
        ListText();
    }

    private void ListRow(int node, string[] cells)
    {
        var rows = _all.Rows.Cast<DataGridViewRow>().ToList();
        var row = rows.FirstOrDefault(x => (int)x.Tag == node);
        if (row is null)
        {
            int at = rows.Count(x => (int)x.Tag < node);
            _all.Rows.Insert(at, 1);
            row = _all.Rows[at];
            row.Tag = node;
        }
        row.SetValues(cells.Cast<object>().ToArray());
        row.DefaultCellStyle.ForeColor = cells[2] == "OK" ? SystemColors.ControlText : cells[2] == NodeReport.NoResult ? SystemColors.GrayText : Color.Firebrick;
    }

    private void ListText()
    {
        int Count(string result) => _all.Rows.Cast<DataGridViewRow>().Count(r => (string)r.Cells[2].Value == result);
        int all = _all.Rows.Count, ok = Count("OK"), open = Count(NodeReport.NoResult);
        Set(_allText, all == 0 ? "No connections are saved for this model yet. A connection is saved as soon as you add a part at a node. Propose all does that for every node at once."
            : $"{all} saved connections. Pass: {ok}. Not calculated: {open}. Need attention: {all - ok - open}. Results are from the last calculation: click Calculate all to use the forces in Robot now. Double-click a row to open it.");
    }

    private static readonly Color NextStep = Color.FromArgb(255, 226, 170);

    /// <summary>The connection with its texts and results.</summary>
    private void ShowDesign()
    {
        Set(_warnings, string.Join(Environment.NewLine, new[] { _report.UpToDate ? _report.Design!.MemberWarning : "" }.Concat(_report.Warnings).Where(w => w != "")));
        Set(_design, _report.DesignText());
        _design.ForeColor = _report.Design is not { } d ? _report.HasParts ? Color.FromArgb(165, 90, 0) : SystemColors.ControlText : !_report.UpToDate ? Color.FromArgb(165, 90, 0)
            : !d.Passes || d.Missing != "" ? Color.Firebrick : Color.DarkGreen;
        _calculate.BackColor = _report.Design != null && !_report.UpToDate ? NextStep : Color.Transparent;
        foreach (var b in _exports) b.Enabled = _report.Design != null;
        Busy(_running != null);
        Status("", false);

        _checks.Rows.Clear();
        foreach (var (cells, passes) in _report.CheckRows()) AddRow(_checks, cells, passes);
        if (!_report.UpToDate) foreach (DataGridViewRow r in _checks.Rows) r.DefaultCellStyle.ForeColor = Color.Silver;   // of other sizes
        _checks.ClearSelection();
        ShowSaved();
        var pages = _report.Design is null ? new[] { _forcesPage, _allPage } : new[] { _checksPage, _femPage, _forcesPage, _allPage };
        if (!pages.SequenceEqual(_tabs.TabPages.Cast<TabPage>()))
        {
            var shown = _tabs.SelectedTab;
            _tabs.TabPages.Clear(); _tabs.TabPages.AddRange(pages);
            _tabs.SelectedTab = pages.Contains(shown) ? shown : _forcesPage;
        }
        _drawing.ShowDesign(_report.Drawn, !_report.UpToDate, _report.Design != null, _report.Found?.NotThere ?? new HashSet<string>(), "");
        ShowFemTable();
        ShowFem();
    }

    // ---- FEM

    private async void RunFem()
    {
        if (_running != null) return;
        if (!_report.CanRunFem)
        {
            _tabs.SelectedTab = _tabs.TabPages.Contains(_femPage) ? _femPage : _tabs.SelectedTab;
            Status(_report.Design is null ? "Parts of the connection are still missing. Complete it first, then run the FEM." : _report.FemText(), true);
            return;
        }
        var report = _report;
        var cancel = _running = new CancellationTokenSource();
        Busy(true);
        _tabs.SelectedTab = _femPage;
        _drawing.ShowFem(null, FemMap.Stress, 0, true);
        _fem.Rows.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double load = 0;
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => Set(_femText, $"Calculating: {load:P0} of the load reached, {clock.Elapsed:m\\:ss}. You can keep working in Robot.");
        timer.Start();
        try
        {
            var job = report.PrepareFem((string?)_case.SelectedItem ?? report.GoverningCase, Meshes[_mesh.SelectedIndex].Size);   // reads Robot, so on this thread
            var result = await Task.Run(() => job(p => load = p, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || IsDisposed) return;
            report.Fem = result;
            RunLog.Append(report.FemText());
        }
        catch (OperationCanceledException) { if (!IsDisposed) Status("FEM calculation stopped.", false); }
        catch (Exception ex)
        {
            RunLog.Append(ex.ToString());
            if (!IsDisposed) Status("FEM: " + ex.Message, true);
        }
        finally
        {
            timer.Stop();
            cancel.Dispose();
            if (_running == cancel) _running = null;
            if (!IsDisposed) { Busy(_running != null); ShowFemTable(); ShowFem(); }
        }
    }

    private void StopFem()
    {
        var run = _running;
        _running = null;
        run?.Cancel();
    }

    private void Busy(bool busy)
    {
        foreach (var b in _runs) b.Enabled = !busy;   // without FEM a click tells why
        foreach (var b in _stops) b.Enabled = busy;
        foreach (var b in _femExports) b.Enabled = !busy && _report.Fem != null;
    }

    private void ShowFemTable()
    {
        Set(_femText, _running != null ? "Calculating..." : _report.FemText());
        _femText.ForeColor = _report.Fem is null ? SystemColors.ControlText : _report.Fem.Passes ? Color.DarkGreen : Color.Firebrick;
        _fem.Rows.Clear();
        foreach (var (cells, passes) in _report.FemRows()) AddRow(_fem, cells, passes);
        _fem.ClearSelection();
    }

    private void ShowFem()
    {
        var map = _showDisplacement.Checked ? FemMap.Displacement : _showStrain.Checked ? FemMap.PlasticStrain : FemMap.Stress;
        double scale = _scale.SelectedIndex <= 0 ? 0 : double.Parse(((string)_scale.SelectedItem).Substring(2));
        _drawing.ShowFem(_showFem.Checked ? _report.Fem : null, map, scale, _smooth.Checked);
    }

    // ---- report

    /// <summary>The report always belongs to the sizes on screen.</summary>
    private void ExportReport()
    {
        if (_report.Design is null) return;
        if (!_report.UpToDate)
        {
            if (MessageBox.Show(this, "The connection is not calculated with these sizes. Calculate it now and make the report?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Calculate();
        }
        ExportPdf(_report.PdfFileName(), _report.ExportPdf);
    }

    private void ExportPdf(string name, Action<string> save)
    {
        string folder = "";
        try { folder = Path.GetDirectoryName(_report.ModelFile) ?? ""; } catch (ArgumentException) { }
        using var dialog = new SaveFileDialog
        {
            Filter = "PDF file (*.pdf)|*.pdf", FileName = name, RestoreDirectory = true,
            InitialDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            save(dialog.FileName);
            Status("Saved: " + dialog.FileName, false);
            RunLog.Append("PDF saved: " + dialog.FileName);
        }
        catch (Exception ex)
        {
            Status(ex is IOException or UnauthorizedAccessException
                ? "Not saved. Close the PDF if it is open, or choose another folder. " + ex.Message
                : "Not saved: " + ex.Message, true);
            RunLog.Append(ex.ToString());
            return;
        }
        finally { UseWaitCursor = false; }
        try { System.Diagnostics.Process.Start(dialog.FileName); }
        catch (System.ComponentModel.Win32Exception) { /* no PDF viewer: the file is saved anyway */ }
    }

    // ---- layout

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _split.SplitterDistance = (int)(_split.Width * 0.64);   // after scaling, so it holds on any screen
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); _checks.ClearSelection(); _forces.ClearSelection(); _all.ClearSelection(); }

    private void WrapText()
    {
        foreach (var l in new[] { _title, _saved, _warnings, _design, _femText, _allText }) l.MaximumSize = new Size(Math.Max(100, _split.Panel2.ClientSize.Width - (l == _femText || l == _allText ? 12 : 0)), 0);
    }

    private void Status(string text, bool bad) { _status.Text = text; _status.ForeColor = bad ? Color.Firebrick : Color.DarkGreen; }
    private static void AddRow(DataGridView g, string[] cells, bool passes)
    {
        int i = g.Rows.Add(cells.Cast<object>().ToArray());
        if (!passes) g.Rows[i].DefaultCellStyle.ForeColor = Color.Firebrick;
    }
    private static void Set(Label l, string text) { l.Text = text; l.Visible = text != ""; }
    private static void AlignRight(DataGridView g, int column) =>
        g.Columns[column].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
    private static Label TextLine(Color color) => new() { Dock = DockStyle.Top, AutoSize = true, ForeColor = color, Padding = new Padding(8, 5, 8, 3) };
    private static DataGridView Table() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, BorderStyle = BorderStyle.None,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, BackgroundColor = SystemColors.Window, GridColor = Color.FromArgb(222, 224, 227),
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
    };
}
