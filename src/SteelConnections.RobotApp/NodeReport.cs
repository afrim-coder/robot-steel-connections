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

/// <summary>What the reader found at one node, the connection designed for it, or the reason there is nothing to show.</summary>
public sealed class NodeReport
{
    public sealed record Row(int Bar, string End, string Section, string Material, ForceSet Forces);

    private static readonly NationalAnnex Annex = NationalAnnex.Netherlands;
    private readonly IReadOnlyList<string> _modelWarnings;
    private readonly IReadOnlyList<(string Type, string Why)> _refused;

    public int? Node { get; }
    public IReadOnlyList<Row> Rows { get; }
    /// <summary>The connection types that fit this joint. The first is proposed.</summary>
    public IReadOnlyList<ConnectionCase> Cases { get; }
    /// <summary>Design shown: the proposal, or the user's own version of it. Null if no type fits.</summary>
    public ConnectionDesign? Design { get; private set; }
    /// <summary>What the program proposed for the type on screen.</summary>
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
                if (changes != "") { KeepSaved = true; _savedWarnings.Add($"The model changed since this connection was saved: {changes}. The saved sizes are kept. Check them, or click Design again."); }
                return;
            }
            KeepSaved = true;
            _savedWarnings.Add($"The saved connection, {saved.Connection}, is not used: {lost}.{(changes == "" ? "" : $" Changes: {changes}.")} This is a new proposal. It replaces the saved one when you change it or click Save.");
        }
        // A type that works comes before one that does not. Of two ways to make a corner, the one with more reserve comes first.
        Cases = cases.Count < 2 ? cases : cases.Select(c => (Case: c, Result: c.Design(Annex))).OrderByDescending(c => c.Result.Passes && c.Result.Missing == "").ThenByDescending(c => c.Result.Passes)
            .ThenBy(c => c.Case is CornerCase ? c.Result.Critical?.Utilization : 0).Select(c => c.Case).ToList();
        if (cases.Count > 0) Propose(Cases[0]);
    }

    public static NodeReport Problem(string message) => new(null, new Row[0], new[] { message });

    /// <summary>Designs the joint as this connection type.</summary>
    public void Choose(ConnectionCase c) { NotCalculated = ""; Propose(c); Changed(); }
    private void Propose(ConnectionCase c) { Design = Proposed = c.Design(Annex); Edited = false; Fem = null; }

    // ---- Advance Steel templates

    /// <summary>The user picked a template that cannot be calculated here: the text to show instead of results. Nothing is designed or saved then.</summary>
    public string NotCalculated { get; private set; } = "";
    /// <summary>The connection at this node that a template stands for, or null.</summary>
    public ConnectionCase? CaseFor(Template t) => t.Type is null ? null : Cases.FirstOrDefault(c => c.Type.Name == t.Type);
    public string TemplateAtNode(Template t) => t.Type is null ? "" : Cases.Count == 0 && _refused.Count == 0 ? "no node read"
        : CaseFor(t) != null ? "fits" : "does not fit: " + _refused.Where(r => r.Type == t.Type).Select(r => r.Why).DefaultIfEmpty("other joint").First();
    /// <summary>Designs the joint as this template. If that is not possible, the window shows why and no results.</summary>
    public void Choose(Template t)
    {
        if (CaseFor(t) is { } c) { if (Design?.Case != c) Choose(c); return; }
        Design = Proposed = null; Edited = false; Fem = null;
        NotCalculated = $"NOT CALCULATED: {t.Name}. " + (t.Type is null ? "This program has no calculation for this template yet." : $"It is calculated by {t.Type}, but that does not fit here: {TemplateAtNode(t).Replace("does not fit: ", "")}.")
            + " Nothing is checked or saved." + (Cases.Count == 0 ? "" : " Choose a type in the list to go back.");
    }

    /// <summary>Checks the user's own sizes against the same forces.</summary>
    public void Check(IReadOnlyDictionary<string, object> values)
    {
        if (Design is null) return;
        Fem = null;
        Design = Design.Case.Verify(Design.Case.Geometry(values), Annex);
        Edited = !Equals(Design.Geometry, Proposed?.Geometry);
        Changed();
    }
    /// <summary>Back to the program's proposal, for the forces in Robot now.</summary>
    public void DesignAgain() { if (Design is { } d) Choose(d.Case); }
    /// <summary>The sizes on screen are the user's own.</summary>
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

    private void Changed() { KeepSaved = false; _savedWarnings.Clear(); }
    /// <summary>The user wants what is on screen.</summary>
    public void Accept() => Changed();

    /// <summary>What must be written, or null if the file already has it or must keep what it has.</summary>
    public SavedConnection? ToSave(double femMesh, DateTime now)
    {
        if (Design is null || Node is null || KeepSaved) return null;
        var s = SavedConnection.From(Node.Value, Design, _members, Edited, femMesh, now, Environment.UserName, PluginVersion());
        return s.SameAs(Saved) ? null : s;
    }
    public void WasSaved(SavedConnection s) => Saved = s;

    public string SavedText() => Saved is null || Design is null ? ""
        : $"Saved {When(Saved)}" + (Saved.SavedBy == "" ? "" : " by " + Saved.SavedBy) + (Restored ? ". The checks use the forces that are in Robot now." : ".");
    public static string When(SavedConnection s) => s.SavedAt?.ToString("dd-MM-yyyy HH:mm") ?? s.SavedText;

    public IEnumerable<string> Warnings => _modelWarnings.Concat(_savedWarnings).Concat(Design?.Case.Warnings ?? new string[0]).Concat(Design?.Warnings ?? new string[0]);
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
        if (Design is null) throw new InvalidOperationException("There is no connection design to export.");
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

    /// <summary>One row for the list of all connections: node, type, result, used, check, who, when, sizes.</summary>
    public string[] ListCells(int node)
    {
        string who = Saved is null ? "" : Saved.Edited ? "user" : "program", when = Saved is null ? "" : When(Saved);
        if (Design is null || Saved is null || (KeepSaved && !Restored))
            return new[] { node.ToString(), Saved?.Connection ?? "", "CHECK NODE", "", Design is null ? string.Join(" ", Warnings.Concat(new[] { JointText() }).Where(x => x != "").Take(1)).Replace(Environment.NewLine, " ") : _savedWarnings[0], who, when, "" };
        var c = Design.Critical;
        string result = !Design.Passes ? "FAILS" : Design.Missing != "" ? "NOT COMPLETE" : KeepSaved ? "MODEL CHANGED" : Design.MemberWarning != "" ? "BEAM OVERLOADED" : "OK";
        string why = result switch { "FAILS" => Design.Detailing.Where(x => !x.Passes).Select(x => x.Name).DefaultIfEmpty(c?.Name ?? "").First(), "NOT COMPLETE" => Design.Missing, "BEAM OVERLOADED" => Design.MemberWarning, "MODEL CHANGED" => _savedWarnings[0], _ => c?.Name ?? "" };
        return new[] { node.ToString(), Design.Case.Name, result, c?.Utilization.ToString("P0") ?? "", why, who, when, Design.Geometry.Describe() };
    }

    // ---- text

    /// <summary>One or two lines saying what connection this is.</summary>
    public string JointText()
    {
        if (Design != null) return Design.Case.Title + ". " + Design.Case.Describe();
        return _refused.Count == 0 || NotCalculated != "" ? "" : "No connection type fits this joint yet." + Environment.NewLine
            + string.Join(Environment.NewLine, _refused.Select(r => $"{r.Type}: {r.Why}."));
    }

    /// <summary>Proposed connection and overall result.</summary>
    public string DesignText()
    {
        if (Design is null) return NotCalculated;
        var c = Design.Critical;
        var failed = Design.Detailing.Concat(Design.Governing.Where(x => !Design.IsMemberCheck(x)).OrderByDescending(x => x.Utilization)).Where(x => !x.Passes).Select(x => x.Name).ToList();
        return (failed.Count == 0 ? Design.Missing == "" ? "CONNECTION PASSES" : $"DESIGN NOT COMPLETE: {Design.Missing}. The other parts pass" : "CONNECTION FAILS" + (Edited ? "" : Proposed is null ? " with the forces in Robot now. Click Design again to look for one that passes" : ", no passing design found, closest one shown")
                + ": " + failed[0] + (failed.Count > 1 ? $" and {failed.Count - 1} more" : ""))
            + (c is null ? "" : $". Most used: {c.Name}, {c.Utilization:P0}.")
            + Environment.NewLine + (Edited ? "Your version: " : Proposed is null ? "Saved proposal: " : "Proposed: ") + Design.Geometry.Describe() + "."
            + (Design.Info == "" ? "" : Environment.NewLine + Design.Info)
            + Environment.NewLine + Design.Annex.Name + " annex. Preliminary: have an engineer check it. " + Design.NotChecked;
    }

    /// <summary>All checks as text cells: name, utilization, result, Ed, Rd, unit, combination, clause, calculation.</summary>
    public IEnumerable<(string[] Cells, bool Passes)> CheckRows()
    {
        if (Design is null) yield break;
        foreach (var c in Design.Governing.OrderByDescending(c => c.Utilization).Concat(Design.Detailing).OrderBy(c => c.Passes))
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
        if (NotCalculated != "") sb.AppendLine(NotCalculated);
        if (Design != null)
        {
            if (Design.MemberWarning != "") sb.AppendLine("! " + Design.MemberWarning);
            sb.AppendLine(DesignText());
            sb.AppendLine(string.Join("\t", CheckColumns));
            foreach (var (cells, _) in CheckRows()) sb.AppendLine(string.Join("\t", cells));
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
