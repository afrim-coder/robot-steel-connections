using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Connections.Corner;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Saving;
using SteelConnections.Fem;
using SteelConnections.Reporting;

namespace SteelConnections.RobotApp;

/// <summary>
/// What the reader found at one node and the connection the user models there. Nothing is designed or calculated
/// by itself: the user chooses a type, sets the sizes, and then calls Calculate.
/// </summary>
public sealed class NodeReport
{
    public sealed record Row(int Bar, string End, string Section, string Material, ForceSet Forces);

    private static readonly NationalAnnex Annex = NationalAnnex.Netherlands;
    private readonly IReadOnlyList<string> _modelWarnings;
    private readonly IReadOnlyList<(string Type, string Why)> _refused;

    public int? Node { get; }
    public IReadOnlyList<Row> Rows { get; }
    /// <summary>The connection types that fit this joint.</summary>
    public IReadOnlyList<ConnectionCase> Cases { get; }
    /// <summary>The connection on screen with its sizes. Null until a type is chosen. Its strength checks count only after Calculate.</summary>
    public ConnectionDesign? Design { get; private set; }
    /// <summary>The last calculation of the type on screen, or null. Compare UpToDate.</summary>
    public ConnectionDesign? Results { get; private set; }
    private DateTime _calculatedAt;
    private string Stamp => _calculatedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    /// <summary>The results belong to the sizes on screen.</summary>
    public bool UpToDate => Design != null && Results != null && Equals(Results.Geometry, Design.Geometry);
    /// <summary>What the program proposed, if the user asked for that.</summary>
    public ConnectionDesign? Proposed { get; private set; }

    public NodeReport(int? node, IReadOnlyList<Row> rows, IReadOnlyList<string> warnings, JointInfo? joint = null, SavedConnection? saved = null)
    {
        _members = joint?.Members ?? new JointMember[0]; Saved = saved;
        Node = node; Rows = rows; _modelWarnings = warnings;
        var (cases, refused) = (new List<ConnectionCase>(), new List<(string, string)>());
        if (joint != null)
            foreach (var type in ConnectionTypes.All)
                if (type.TryCreate(joint, out string why) is { } fits) cases.Add(fits); else if (!refused.Contains((type.Name, why))) refused.Add((type.Name, why));
        _refused = refused;
        string lost = "";
        if (saved != null && cases.Count > 0)
        {
            string changes = saved.Changes(_members);
            if (saved.Restore(cases, out lost) is { } found)
            {
                Cases = cases;
                Design = found.Case.Verify(found.Geometry, Annex);
                Edited = saved.Edited; Restored = true;
                if (changes != "") { KeepSaved = true; _savedWarnings.Add($"The model changed since this connection was saved: {changes}. The saved sizes are kept. Check them, click Calculate, and click Save to keep them."); }
                return;
            }
            KeepSaved = true;
            _savedWarnings.Add($"The saved connection, {saved.Connection}, is not used: {lost}.{(changes == "" ? "" : $" Changes: {changes}.")} It stays in the file until you choose a connection here.");
        }
        Cases = cases;
    }

    public static NodeReport Problem(string message) => new(null, new Row[0], new[] { message });

    /// <summary>Starts this connection type with usual sizes, or with those it had before in this window. Nothing is calculated.</summary>
    public void Choose(ConnectionCase c)
    {
        Leave();
        NotCalculated = "";
        if (_left.TryGetValue(c, out var was)) (Design, Proposed, Edited, Results) = was;
        else (Design, Proposed, Edited, Results) = (c.Verify(c.StartSizes(Annex), Annex), null, true, null);
        Changed();
    }
    /// <summary>Remembers the sizes of the type on screen, for when the user comes back to it.</summary>
    private void Leave()
    {
        if (Design != null) _left[Design.Case] = (Design, Proposed, Edited, Results);
        (Design, Proposed, Results, Fem, Edited) = (null, null, null, null, false);
    }
    private readonly Dictionary<ConnectionCase, (ConnectionDesign?, ConnectionDesign?, bool, ConnectionDesign?)> _left = new();

    /// <summary>Runs the checks for the sizes on screen with the forces read from Robot.</summary>
    public void Calculate()
    {
        if (Design is null) return;
        (Results, _calculatedAt, _touched) = (Design, DateTime.Now, true);
    }

    /// <summary>Sets the lightest sizes that pass. They still have to be calculated.</summary>
    public void ProposeSizes() { if (Design is { } d) Propose(d.Case); }
    private void Propose(ConnectionCase c) { Design = Proposed = c.Design(Annex); Edited = false; Fem = null; Changed(); }

    /// <summary>
    /// Chooses the type too. One that works comes before one that does not. Of two ways to make a corner,
    /// the one with more reserve comes first.
    /// </summary>
    public void ProposeBest()
    {
        if (Cases.Count == 0) return;
        Propose(Cases.Count == 1 ? Cases[0] : Cases.Select(c => (Case: c, Result: c.Design(Annex))).OrderByDescending(c => c.Result.Passes && c.Result.Missing == "").ThenByDescending(c => c.Result.Passes)
            .ThenBy(c => c.Case is CornerCase ? c.Result.Critical?.Utilization : 0).First().Case);
    }

    // ---- Advance Steel templates

    /// <summary>The user picked a template that cannot be calculated here: the text to show instead of results. Nothing is designed or saved then.</summary>
    public string NotCalculated { get; private set; } = "";
    /// <summary>The connection at this node that a template stands for, or null.</summary>
    public ConnectionCase? CaseFor(Template t) => t.Type is null ? null : Cases.FirstOrDefault(c => c.Type.Name == t.Type);
    public string TemplateAtNode(Template t) => t.Type is null ? "" : Cases.Count == 0 && _refused.Count == 0 ? "no node read"
        : CaseFor(t) != null ? "fits" : "does not fit: " + _refused.Where(r => r.Type == t.Type).Select(r => r.Why).DefaultIfEmpty("other joint").First();
    /// <summary>Starts the connection that this template stands for. If that is not possible, the window shows why and no results.</summary>
    public void Choose(Template t)
    {
        if (CaseFor(t) is { } c) { if (Design?.Case != c) Choose(c); return; }
        Leave();
        NotCalculated = $"NOT CALCULATED: {t.Name}. " + (t.Type is null ? "This program has no calculation for this template yet." : $"It is calculated by {t.Type}, but that does not fit here: {TemplateAtNode(t).Replace("does not fit: ", "")}.")
            + " Nothing is checked or saved." + (Cases.Count == 0 ? "" : " Choose a type in the list to go back.");
    }

    /// <summary>Takes over the sizes from the ribbon. Results of other sizes are out of date then.</summary>
    public void Change(IReadOnlyDictionary<string, object> values)
    {
        if (Design is null) return;
        Fem = null;
        Design = Design.Case.Verify(Design.Case.Geometry(values), Annex);
        Edited = !Equals(Design.Geometry, Proposed?.Geometry);
        Changed();
    }
    /// <summary>The sizes on screen are the user's own, not a proposal of the program.</summary>
    public bool Edited { get; private set; }

    // ---- saved connection

    private readonly IReadOnlyList<JointMember> _members;
    private readonly List<string> _savedWarnings = new();

    /// <summary>The connection in the file beside the model, or null.</summary>
    public SavedConnection? Saved { get; private set; }
    /// <summary>The design on screen came from that file.</summary>
    public bool Restored { get; private set; }
    /// <summary>The saved connection does not match the model. It stays in the file until the user decides.</summary>
    public bool KeepSaved { get; private set; }

    private bool _touched;   // the user did something here. Only reading a node saves nothing.
    private void Changed() { KeepSaved = false; _touched = true; _savedWarnings.Clear(); }
    /// <summary>The user wants what is on screen.</summary>
    public void Accept() => Changed();

    /// <summary>What must be written, or null if the file already has it or must keep what it has.</summary>
    public SavedConnection? ToSave(double femMesh, DateTime now)
    {
        if (Design is null || Node is null || KeepSaved || (Saved is null && !_touched)) return null;
        var s = SavedConnection.From(Node.Value, Design, _members, Edited, femMesh, now, Environment.UserName, PluginVersion());
        if (UpToDate && s.SameSizes(Saved) && string.CompareOrdinal(Saved!.CalculatedText, Stamp) > 0) s.TakeResult(Saved);   // Calculate all was later
        else if (UpToDate)
        {
            (s.Result, s.Check) = Outcome(Results!);
            (s.Used, s.CalculatedText) = (Results!.Critical?.Utilization ?? 0, Stamp);
        }
        else if (Results is null && s.SameSizes(Saved)) s.TakeResult(Saved!);   // not calculated since it was opened
        return s.SameAs(Saved) ? null : s;
    }
    public void WasSaved(SavedConnection s) => Saved = s;

    public string SavedText() => Saved is null || Design is null ? ""
        : $"Saved {When(Saved)}" + (Saved.SavedBy == "" ? "" : " by " + Saved.SavedBy) + ".";
    public static string When(SavedConnection s) => Day(s.SavedText);
    private static string Day(string? saved) => DateTime.TryParse(saved, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToString("dd-MM-yyyy HH:mm") : saved ?? "";

    /// <summary>Before the calculation only what is known without results: the model, and parts that do not fit.</summary>
    public IEnumerable<string> Warnings => _modelWarnings.Concat(_savedWarnings).Concat(Design?.Case.Warnings ?? new string[0])
        .Concat(Design is null ? new string[0] : UpToDate ? Design.Warnings : Design.EarlyWarnings.Concat(DoesNotFit(Design)));
    private static IEnumerable<string> DoesNotFit(ConnectionDesign d)
    {
        var list = d.Detailing.Where(c => !c.Passes).Select(c => { var (need, have, unit) = CheckFormat.Values(c); return $"{c.Name.Replace("Detailing: ", "")} (needs {need} {unit}, is {have} {unit})"; }).ToList();
        return list.Count == 0 ? list : new List<string> { "Does not fit: " + string.Join("; ", list) + "." };
    }
    public IEnumerable<string> CaseNames => Design?.Case.CaseNames ?? new string[0];
    public string GoverningCase => Design?.Critical?.GoverningCombination ?? CaseNames.FirstOrDefault() ?? "";

    // ---- FEM: cap plates only for now

    /// <summary>FEM result of the design on screen, or null.</summary>
    public CapPlateFemResult? Fem { get; set; }
    public bool CanRunFem => Design is CapPlateResult { HasFem: true };
    /// <summary>Reads the bar forces at the FEM model's cuts: joint, combination, beam half length and column length in mm.</summary>
    public Func<BeamOverColumn, string, double, double, CapPlateFemLoads>? ReadCuts { get; set; }
    /// <summary>Lengths of the shorter beam part and the column, mm.</summary>
    public Func<BeamOverColumn, (double Beam, double Column)>? BarLengths { get; set; }

    /// <summary>Reads the loads from Robot and returns the calculation, which can run on another thread.</summary>
    public Func<Action<double>, CancellationToken, CapPlateFemResult> PrepareFem(string caseName, double elementSize)
    {
        if (Design is not CapPlateResult { HasFem: true, Design: var d, Case: CapPlateCase { Joint: var joint } } || ReadCuts is null || BarLengths is null)
            throw new InvalidOperationException("There is no FEM for this connection.");
        string ccx = CalculixRunner.DefaultPath;
        if (!System.IO.File.Exists(ccx)) throw new InvalidOperationException("CalculiX is not installed. It must be here: " + ccx);
        var lengths = BarLengths(joint);
        var size = CapPlateFem.Size(d.Members, d.Geometry, lengths.Beam, lengths.Column, elementSize);
        var loads = ReadCuts(joint, caseName, size.BeamHalfLength!.Value, CapPlateFem.ColumnCut(d.Members, d.Geometry, size));
        return (progress, cancel) =>
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SteelConnections", "fem-" + Guid.NewGuid().ToString("N"));
            try { return CapPlateFem.Run(d.Members, d.Geometry, size, loads, d.Annex, ccx, dir, progress, cancel); }
            finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { } }
        };
    }

    public string FemText() => Design is null ? ""
        : !CanRunFem ? $"There is no FEM for this connection yet. Only a cap plate on one column below the beam, square to it, has it."
        : Fem is null ? "Not calculated yet. Click Run FEM in the ribbon. It takes about 2 minutes with the normal mesh and about 8 minutes with the extra fine one. Larger beams take longer."
        : (Fem.Passes ? "FEM: the full load is carried within 5 % plastic strain." : $"FEM: the full load is NOT carried. {Fem.StopReason}.")
          + Environment.NewLine + $"{Fem.CaseName}. Results and colours are at {Fem.LoadFactor:P0} of the load. Calculated in {Fem.Seconds / 60:0.0} min.";

    public IEnumerable<(string[] Cells, bool Passes)> FemRows() => Fem is null ? Enumerable.Empty<(string[], bool)>() : ConnectionReport.FemRows(Fem);

    // ---- PDF

    /// <summary>Project data for the PDF, read together with the forces.</summary>
    public string ProjectName { get; set; } = "";
    public string ModelFile { get; set; } = "";
    public string RobotVersion { get; set; } = "";

    /// <summary>Writes the PDF that shows how the FEM was solved, step by step.</summary>
    public void ExportFemPdf(string path)
    {
        if (Design is null || Fem is null) throw new InvalidOperationException("Run the FEM first.");
        FemReport.Save(path, Design, Info(), Fem);
    }
    public string FemPdfFileName() => PdfFileName().Replace(".pdf", " - FEM steps.pdf");

    /// <summary>Writes the PDF report of the design on screen.</summary>
    public void ExportPdf(string path)
    {
        if (Design is null || !UpToDate) throw new InvalidOperationException("Click Calculate first.");
        ConnectionReport.Save(path, Design, Info(), Fem);
    }

    private ReportInfo Info()
    {
        return new ReportInfo(ProjectName, ModelFile, Node ?? 0, DateTime.Now, RobotVersion, PluginVersion(),
            Environment.UserName, Edited, Warnings.ToList(),
            Saved is null || KeepSaved ? "Not saved with the model" : $"Saved with the model {When(Saved)} by {Saved.SavedBy}");
    }

    private static string PluginVersion()
    {
        var version = typeof(NodeReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        int plus = version.IndexOf('+');   // version+git commit
        if (plus >= 0) version = version.Substring(0, plus) + ", commit " + version.Substring(plus + 1, Math.Min(7, version.Length - plus - 1));
        return version;
    }

    public string PdfFileName()
    {
        string name = $"{ProjectName} - node {Node} - {Design?.Case.Name.ToLowerInvariant().Replace(":", "")}.pdf";
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    private static (string Result, string Why) Outcome(ConnectionDesign d) =>
        !d.Passes ? ("FAILS", d.Detailing.Where(x => !x.Passes).Select(x => x.Name).DefaultIfEmpty(d.Critical?.Name ?? "").First())
        : d.Missing != "" ? ("NOT COMPLETE", d.Missing) : d.MemberWarning != "" ? ("BEAM OVERLOADED", d.MemberWarning) : ("OK", d.Critical?.Name ?? "");

    public const string NoResult = "not calculated";
    /// <summary>One row for the list of all connections: node, type, result, used, check, calculated, sizes by, saved, sizes.</summary>
    public static string[] ListCells(SavedConnection s) => new[] { s.Node.ToString(), s.Connection, string.IsNullOrEmpty(s.Result) ? NoResult : s.Result!,
        string.IsNullOrEmpty(s.Result) ? "" : s.Used.ToString("P0"), s.Check ?? "", Day(s.CalculatedText), s.Edited ? "user" : "program", When(s), s.Sizes ?? "" };

    /// <summary>The same row for a node that was read again. It says so if the saved connection does not match the model any more.</summary>
    public string[] ListCells(int node)
    {
        var cells = Saved is null ? new[] { node.ToString(), "", "", "", "", "", "", "", "" } : ListCells(Saved);
        if (Design is null || Saved is null || (KeepSaved && !Restored))
            (cells[2], cells[3], cells[4]) = ("CHECK NODE", "", Warnings.Concat(new[] { JointText() }).Where(x => x != "").DefaultIfEmpty("").First().Replace(Environment.NewLine, " "));
        else if (KeepSaved) (cells[2], cells[4]) = ("MODEL CHANGED", _savedWarnings[0]);
        return cells;
    }

    // ---- text

    /// <summary>One or two lines saying what connection this is. Before a type is chosen: the members.</summary>
    public string JointText()
    {
        if (Design != null) return Design.Case.Title + ". " + Design.Case.Describe();
        if (Cases.Count > 0) return "Members: " + string.Join("; ", _members.GroupBy(m => m.Bar).Select(g => $"{(Math.Abs(g.First().Dz) > 0.9 ? "column" : "beam")} {g.Key}, {g.First().Section.Name}, {g.First().Material}")) + ".";
        return _refused.Count == 0 || NotCalculated != "" ? "" : "No connection type fits this joint yet." + Environment.NewLine
            + string.Join(Environment.NewLine, _refused.Select(r => $"{r.Type}: {r.Why}."));
    }

    /// <summary>What to do next, or the result.</summary>
    public string DesignText()
    {
        if (Design is null)
            return NotCalculated != "" ? NotCalculated : Cases.Count == 0 ? ""
                : $"Choose a connection in the list, or a template. These fit here: {string.Join(", ", Cases.Select(c => c.Name))}.";
        string sizes = Environment.NewLine + (Edited ? "Sizes: " : "Proposed sizes: ") + Design.Geometry.Describe() + ".";
        if (Results is null) return "NOT CALCULATED YET. Set the plates, bolts and welds, then click Calculate." + sizes + LastResult();
        if (!UpToDate) return "OUT OF DATE. The sizes changed after the calculation. Click Calculate again." + sizes;
        var c = Design.Critical;
        var failed = Design.Detailing.Concat(Design.Governing.Where(x => !Design.IsMemberCheck(x)).OrderByDescending(x => x.Utilization)).Where(x => !x.Passes).Select(x => x.Name).ToList();
        return (failed.Count == 0 ? Design.Missing == "" ? "CONNECTION PASSES" : $"DESIGN NOT COMPLETE: {Design.Missing}. The other parts pass" : "CONNECTION FAILS" + (Edited || Proposed is null ? "" : ", no passing sizes found, closest ones shown")
                + ": " + failed[0] + (failed.Count > 1 ? $" and {failed.Count - 1} more" : ""))
            + (c is null ? "" : $". Most used: {c.Name}, {c.Utilization:P0}.") + sizes
            + (Design.Info == "" ? "" : Environment.NewLine + Design.Info)
            + Environment.NewLine + Design.Annex.Name + " annex. Preliminary: have an engineer check it. " + Design.NotChecked;
    }

    /// <summary>The result that was saved with exactly these sizes.</summary>
    private string LastResult() => Saved is null || string.IsNullOrEmpty(Saved.Result) || !SavedConnection.From(Saved.Node, Design!, _members, Edited, 0, DateTime.Now, "", "").SameSizes(Saved) ? ""
        : Environment.NewLine + $"Last calculated {Day(Saved.CalculatedText)}: {Saved.Result}, {Saved.Used:P0}. The forces in Robot can be different now.";

    /// <summary>All checks of the last calculation as text cells: name, utilization, result, Ed, Rd, unit, combination, clause, calculation.</summary>
    public IEnumerable<(string[] Cells, bool Passes)> CheckRows()
    {
        if (Results is null) yield break;
        foreach (var c in Results.Governing.OrderByDescending(c => c.Utilization).Concat(Results.Detailing).OrderBy(c => c.Passes))
        {
            var (ed, rd, unit) = CheckFormat.Values(c);
            yield return (new[] { c.Name, c.Utilization.ToString("0.00"), c.Passes ? "OK" : "FAILS", ed, rd, unit,
                c.GoverningCombination ?? "", c.Clause, c.Formula + "  |  " + c.Substitution }, c.Passes);
        }
    }

    public static readonly string[] CheckColumns = { "Check", "Utilization", "Result", "Design value", "Resistance", "Unit", "Combination", "Clause", "Calculation" };

    public string ToText()
    {
        var sb = new StringBuilder();
        if (Node != null) sb.AppendLine($"Node {Node}. N tension positive. Forces in kN, moments in kNm.");
        foreach (string w in Warnings) sb.AppendLine("! " + w);
        if (JointText() != "") sb.AppendLine(JointText());
        if (Design is null && DesignText() != "") sb.AppendLine(DesignText());
        if (Design != null)
        {
            if (UpToDate && Design.MemberWarning != "") sb.AppendLine("! " + Design.MemberWarning);
            sb.AppendLine(DesignText());
            if (UpToDate)
            {
                sb.AppendLine(string.Join("\t", CheckColumns));
                foreach (var (cells, _) in CheckRows()) sb.AppendLine(string.Join("\t", cells));
            }
            sb.AppendLine();
        }
        if (Rows.Count == 0) return sb.ToString();
        sb.AppendLine(string.Join("\t", "Bar", "End", "Section", "Material", "Combination", "N", "Vy", "Vz", "Mx", "My", "Mz"));
        foreach (var r in Rows)
            sb.AppendLine(string.Join("\t", new[] { r.Bar.ToString(), r.End, r.Section, r.Material, r.Forces.CaseName }.Concat(Values(r.Forces))));
        return sb.ToString();
    }

    /// <summary>N, Vy, Vz in kN and Mx, My, Mz in kNm, one decimal.</summary>
    public static string[] Values(ForceSet f) =>
        new[] { f.N / 1e3, f.Vy / 1e3, f.Vz / 1e3, f.Mx / 1e6, f.My / 1e6, f.Mz / 1e6 }
            .Select(v => v.ToString("0.0", CultureInfo.CurrentCulture)).ToArray();
}
