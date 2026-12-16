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
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Saving;
using SteelConnections.Fem;
using SteelConnections.Reporting;

namespace SteelConnections.RobotApp;

/// <summary>
/// What the reader found at one node and the connection the user builds there. It starts with the bare members.
/// The user adds parts: plates, bolts, welds. Which connection type that is follows from the parts. Nothing is
/// designed or calculated by itself.
/// </summary>
public sealed class NodeReport
{
    public sealed record Row(int Bar, string End, string Section, string Material, ForceSet Forces);

    internal static readonly NationalAnnex Annex = NationalAnnex.Netherlands;
    private readonly IReadOnlyList<string> _modelWarnings;
    private readonly IReadOnlyList<(string Type, string Why)> _refused;

    public int? Node { get; }
    public IReadOnlyList<Row> Rows { get; }
    /// <summary>The connection types that fit this joint.</summary>
    public IReadOnlyList<ConnectionCase> Cases { get; }
    /// <summary>What the user put on the members, in the order of the list.</summary>
    public IReadOnlyList<ConnectionPart> Parts { get; private set; } = new ConnectionPart[0];
    public bool HasParts => Parts.Any(p => !p.IsMembers);
    /// <summary>What the parts add up to. Null if no connection type fits the joint.</summary>
    public Recognition? Found { get; private set; }
    /// <summary>For the drawing. Parts that are not there yet have usual sizes in it and must be left out.</summary>
    public ConnectionDesign? Drawn { get; private set; }
    /// <summary>The connection on screen if all parts are there. Its strength checks count only after Calculate.</summary>
    public ConnectionDesign? Design => HasParts && Found is { Complete: true } ? Drawn : null;
    /// <summary>The last calculation of the type on screen, or null. Compare UpToDate.</summary>
    public ConnectionDesign? Results { get; private set; }
    private DateTime _calculatedAt;
    private string Stamp => _calculatedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    /// <summary>The results belong to the sizes on screen.</summary>
    public bool UpToDate => Design != null && Results != null && Results.Case == Design.Case && Equals(Results.Geometry, Design.Geometry);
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
            if (saved.Restore(cases, Annex, out lost) is { } found)
            {
                Cases = cases;
                saved.Convert(found.Parts);
                Set(found.Parts);
                Edited = saved.Edited; Restored = true;
                if (changes != "") { KeepSaved = true; _savedWarnings.Add($"The model changed since this connection was saved: {changes}. The saved sizes are kept. Check them, click Calculate, and click Save to keep them."); }
                return;
            }
            KeepSaved = true;
            _savedWarnings.Add($"The saved connection, {saved.Connection}, is not used: {lost}.{(changes == "" ? "" : $" Changes: {changes}.")} It stays in the file until you choose a connection here.");
        }
        Cases = cases;
        Set(new ConnectionPart[0]);
    }

    public static NodeReport Problem(string message) => new(null, new Row[0], new[] { message });

    /// <summary>Takes over a list of parts and finds out what connection they make.</summary>
    private void Set(IReadOnlyList<ConnectionPart> parts)
    {
        Parts = parts;
        Found = PartList.Recognise(Cases, parts, Annex);
        Drawn = Found?.Case.Verify(Found.Geometry, Annex);
        _note = "";
    }
    private void Edit(IReadOnlyList<ConnectionPart> parts)
    {
        Fem = null;
        Set(parts);
        Edited = Design is null || !Equals(Design.Geometry, Proposed?.Geometry);
        Changed();
    }
    private string _note = "";

    // ---- parts

    /// <summary>What can be added, and why the rest cannot.</summary>
    public IReadOnlyList<AddOption> Options(params PartKind[] kinds) => PartList.Options(Cases, Parts).Where(o => kinds.Contains(o.Slot.Kind)).ToList();

    /// <summary>Adds a part with usual sizes, or with those it had when it was deleted here.</summary>
    public ConnectionPart Add(PartSlot slot)
    {
        var parts = PartList.Add(Cases, Parts, slot, Annex);
        if (_deleted.TryGetValue((slot.Key, slot.Host), out var was))
        {
            parts[parts.Count - 1] = was;
            var now = PartList.Recognise(Cases, parts, Annex)!;   // sizes that it shares with another part may have changed since
            parts = PartList.Change(now.Case, parts, now.Case.Slots.First(s => s.Fits(was)).Inputs.ToDictionary(k => k, k => now.Values[k]));
        }
        Edit(parts);
        return Parts.First(slot.Fits);
    }
    private readonly Dictionary<(string, string), ConnectionPart> _deleted = new();

    /// <summary>Deletes a part, and the bolts and welds on it.</summary>
    public void Delete(ConnectionPart part)
    {
        if (part.IsMembers) return;
        var left = PartList.Remove(Cases, Parts, part);
        foreach (var p in Parts.Except(left)) _deleted[(p.Key, p.Host)] = p;
        Edit(left);
    }

    /// <summary>Puts a part higher (−1) or lower (1) in the list. That changes nothing in the connection.</summary>
    public void Move(ConnectionPart part, int way)
    {
        var parts = Parts.ToList();
        int at = parts.FindIndex(p => p.SamePlace(part)), to = at + way;
        if (at < 0 || to < 0 || to >= parts.Count || parts[to].IsMembers) return;
        (parts[at], parts[to]) = (parts[to], parts[at]);
        Parts = parts;
        _touched = true;
    }

    /// <summary>Back to the bare members. The saved connection of this node goes away too.</summary>
    public void StartAgain()
    {
        Leave();
        Set(new ConnectionPart[0]);
        _left.Clear(); _deleted.Clear();
        Changed();
    }

    /// <summary>
    /// Puts the standard parts of this connection type on the members. Parts that are there already and belong
    /// to it stay as they are. A type that was used before in this window comes back with its sizes.
    /// </summary>
    public void Choose(ConnectionCase c)
    {
        var standard = PartList.Of(c, c.StartSizes(Annex));
        if (HasParts && Found!.Case == c)
        {
            Edit(Parts.Concat(standard.Where(s => !Parts.Any(p => p.SamePlace(s)))).ToList());
            return;
        }
        Leave();
        if (_left.TryGetValue(c, out var was)) { Set(was.Item1); (Proposed, Edited, Results) = (was.Item2, was.Item3, was.Item4); }
        else { Set(standard); Edited = true; }
        Changed();
    }
    /// <summary>Remembers the parts of the type on screen, for when the user comes back to it.</summary>
    private void Leave()
    {
        if (HasParts) _left[Found!.Case] = (Parts, Proposed, Edited, Results);
        (Proposed, Results, Fem, Edited) = (null, null, null, false);
    }
    private readonly Dictionary<ConnectionCase, (IReadOnlyList<ConnectionPart>, ConnectionDesign?, bool, ConnectionDesign?)> _left = new();

    /// <summary>Runs the checks for the sizes on screen with the forces read from Robot.</summary>
    public void Calculate()
    {
        if (Design is null) return;
        (Results, _calculatedAt, _touched) = (Design, DateTime.Now, true);
    }

    /// <summary>Gives the parts that are there the lightest sizes that pass. They still have to be calculated.</summary>
    public void ProposeSizes()
    {
        if (!HasParts) return;
        var c = Found!.Case;
        Proposed = c.Design(Annex, Found.Geometry);
        var best = PartList.Of(c, Proposed.Geometry);
        Edit(Parts.Select(p => best.FirstOrDefault(b => b.SamePlace(p)) ?? p).ToList());
        var more = best.Where(b => !b.IsMembers && !Parts.Any(p => p.SamePlace(b))).Select(Found.NameOf).ToList();
        if (more.Count > 0) _note = $"The proposed sizes count on parts that are not there: {string.Join("; ", more)}. Add them and click Propose sizes again.";
    }
    private void Propose(ConnectionCase c) { Proposed = c.Design(Annex); Edit(PartList.Of(c, Proposed.Geometry)); }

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

    /// <summary>The connection at this node that a template stands for, or null.</summary>
    public ConnectionCase? CaseFor(Template t) => t.Type is null ? null : Cases.FirstOrDefault(c => c.Type.Name == t.Type);
    public string TemplateAtNode(Template t) => t.Type is null ? "" : Cases.Count == 0 && _refused.Count == 0 ? "no node read"
        : CaseFor(t) != null ? "fits" : "does not fit: " + _refused.Where(r => r.Type == t.Type).Select(r => r.Why).DefaultIfEmpty("other joint").First();
    /// <summary>Takes over the sizes from the ribbon. Results of other sizes are out of date then.</summary>
    public void Change(IReadOnlyDictionary<string, object> values)
    {
        if (Found != null) Edit(PartList.Change(Found.Case, Parts, values));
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
        if (Found is null || Node is null || KeepSaved || (!_touched && Saved is null) || (Saved is null && !HasParts)) return null;
        var s = SavedConnection.From(Node.Value, Found, Parts, _members, Edited, femMesh, now, Environment.UserName, PluginVersion());
        if (!Found.Complete) (s.Result, s.Check) = (PartsMissing, Found.Needs);
        else if (UpToDate && s.SameSizes(Saved) && string.CompareOrdinal(Saved!.CalculatedText, Stamp) > 0) s.TakeResult(Saved);   // Calculate all was later
        else if (UpToDate)
        {
            (s.Result, s.Check) = Outcome(Results!);
            (s.Used, s.CalculatedText) = (Results!.Critical?.Utilization ?? 0, Stamp);
        }
        else if (Results is null && s.SameSizes(Saved)) s.TakeResult(Saved!);   // not calculated since it was opened
        return s.SameAs(Saved) ? null : s;
    }
    public void WasSaved(SavedConnection s) => Saved = s.IsEmpty ? null : s;

    public string SavedText() => Saved is null || !HasParts ? ""
        : $"Saved {When(Saved)}" + (Saved.SavedBy == "" ? "" : " by " + Saved.SavedBy) + ".";
    public static string When(SavedConnection s) => Day(s.SavedText);
    private static string Day(string? saved) => DateTime.TryParse(saved, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToString("dd-MM-yyyy HH:mm") : saved ?? "";

    /// <summary>Before the calculation only what is known without results: the model, and parts that do not fit.</summary>
    public IEnumerable<string> Warnings => _modelWarnings.Concat(_savedWarnings).Concat(HasParts ? Found!.Case.Warnings : new string[0])
        .Concat(HasParts && Found!.Unused.Count > 0 ? new[] { $"Not included in the calculation: {string.Join("; ", Found.Unused.Select(Found.NameOf))}." } : new string[0])
        .Concat(_note == "" ? new string[0] : new[] { _note })
        .Concat(Design is null ? new string[0] : UpToDate ? Design.Warnings : Design.EarlyWarnings.Concat(DoesNotFit(Design)));
    private static IEnumerable<string> DoesNotFit(ConnectionDesign d)
    {
        var list = d.Detailing.Where(c => !c.Passes).Select(c => { var (need, have, unit) = CheckFormat.Values(c); return $"{c.Name.Replace("Detailing: ", "")} (needs {need} {unit}, is {have} {unit})"; }).ToList();
        return list.Count == 0 ? list : new List<string> { "Does not fit: " + string.Join("; ", list) + "." };
    }
    public IEnumerable<string> CaseNames => Design?.Case.CaseNames ?? new string[0];
    public string GoverningCase => Design?.Critical?.GoverningCombination ?? CaseNames.FirstOrDefault() ?? "";

    // ---- FEM: cap plates and Platform T for now

    /// <summary>FEM result of the design on screen, or null.</summary>
    public FemResult? Fem { get; set; }
    public bool CanRunFem => Design != null && NoFem is null;
    /// <summary>Why the design has no FEM, or null if it has.</summary>
    private string? NoFem => Design switch
    {
        CapPlateResult c => c.HasFem ? null : "FEM for a cap plate only works on one column below the beam, square to it.",
        PlatformTResult t => PlatformTFem.WhyNot(t),
        _ => $"FEM is not available yet for this type of connection ({Design?.Case.Name}). It works for a cap plate and a Platform T. The checks by formula are complete without it.",
    };
    /// <summary>Reads the bar forces at the FEM model's cuts: joint, combination, beam half length and column length in mm.</summary>
    public Func<BeamOverColumn, string, double, double, CapPlateFemLoads>? ReadCuts { get; set; }
    /// <summary>Lengths of the shorter beam part and the column, mm.</summary>
    public Func<BeamOverColumn, (double Beam, double Column)>? BarLengths { get; set; }

    /// <summary>Reads the loads from Robot and returns the calculation, which can run on another thread.</summary>
    public Func<Action<double>, CancellationToken, FemResult> PrepareFem(string caseName, double elementSize)
    {
        string ccx = CalculixRunner.DefaultPath;
        if (!System.IO.File.Exists(ccx)) throw new InvalidOperationException("CalculiX is not installed. It must be here: " + ccx);
        if (Design is PlatformTResult tee) return (progress, cancel) => InFolder(dir => PlatformTFem.Run(tee, caseName, elementSize, ccx, dir, progress, cancel));
        if (Design is not CapPlateResult { HasFem: true, Design: var d, Case: CapPlateCase { Joint: var joint } } || ReadCuts is null || BarLengths is null)
            throw new InvalidOperationException("There is no FEM for this connection.");
        var lengths = BarLengths(joint);
        var size = CapPlateFem.Size(d.Members, d.Geometry, lengths.Beam, lengths.Column, elementSize);
        var loads = ReadCuts(joint, caseName, size.BeamHalfLength!.Value, CapPlateFem.ColumnCut(d.Members, d.Geometry, size));
        return (progress, cancel) => InFolder(dir => CapPlateFem.Run(d.Members, d.Geometry, size, loads, d.Annex, ccx, dir, progress, cancel));
    }

    /// <summary>Runs in a working folder that is gone afterwards.</summary>
    private static FemResult InFolder(Func<string, FemResult> run)
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SteelConnections", "fem-" + Guid.NewGuid().ToString("N"));
        try { return run(dir); }
        finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public string FemText() => Design is null ? ""
        : NoFem is { } why ? why
        : Fem is null ? "Not calculated yet. Click Run FEM in the ribbon. It takes about " + (Design is PlatformTResult ? "3 minutes with the normal mesh and about 6" : "2 minutes with the normal mesh and about 8") + " minutes with the extra fine one. Larger beams take longer."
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

    public const string NoResult = "not calculated", PartsMissing = "PARTS MISSING";
    /// <summary>One row for the list of all connections: node, type, result, used, check, calculated, sizes by, saved, sizes.</summary>
    public static string[] ListCells(SavedConnection s) => new[] { s.Node.ToString(), s.Connection, string.IsNullOrEmpty(s.Result) ? NoResult : s.Result!,
        string.IsNullOrEmpty(s.Result) ? "" : s.Used.ToString("P0"), s.Check ?? "", Day(s.CalculatedText), s.Edited ? "user" : "program", When(s), s.Sizes ?? "" };

    /// <summary>The same row for a node that was read again. It says so if the saved connection does not match the model any more.</summary>
    public string[] ListCells(int node)
    {
        var cells = Saved is null ? new[] { node.ToString(), "", "", "", "", "", "", "", "" } : ListCells(Saved);
        if (!HasParts || Saved is null || (KeepSaved && !Restored))
            (cells[2], cells[3], cells[4]) = ("CHECK NODE", "", Warnings.Concat(new[] { JointText() }).Where(x => x != "").DefaultIfEmpty("").First().Replace(Environment.NewLine, " "));
        else if (KeepSaved) (cells[2], cells[4]) = ("MODEL CHANGED", _savedWarnings[0]);
        return cells;
    }

    // ---- text

    /// <summary>One or two lines saying what connection this is. Before a type is chosen: the members.</summary>
    public string JointText()
    {
        if (HasParts) return Found!.Case.Title + ". " + Found.Case.Describe();
        if (Cases.Count > 0) return "Members: " + string.Join("; ", _members.GroupBy(m => m.Bar).Select(g => $"{(Math.Abs(g.First().Dz) > 0.9 ? "column" : "beam")} {g.Key}, {g.First().Section.Name}, {g.First().Material}")) + ".";
        return _refused.Count == 0 ? "" : "No connection type fits this joint yet." + Environment.NewLine
            + string.Join(Environment.NewLine, _refused.Select(r => $"{r.Type}: {r.Why}."));
    }

    /// <summary>What to do next, or the result.</summary>
    public string DesignText()
    {
        if (Cases.Count == 0) return "";
        if (!HasParts) return "These are the bare members. Click Add plate to start. Then add bolts, welds and what else is needed, and click Calculate." + Environment.NewLine
            + $"Or choose a ready connection in the list or a template. These fit here: {string.Join(", ", Cases.Select(c => c.Name))}.";
        if (Design is null) return $"PARTS MISSING. {Found!.Needs}." + Environment.NewLine + "Add them with the buttons at the top, or double-click them in the list of parts. Then click Calculate.";
        string sizes = Environment.NewLine + (Edited ? "Sizes: " : "Proposed sizes: ") + Design.Geometry.Describe() + ".";
        if (Results is null) return "NOT CALCULATED YET. All parts are there. Set their sizes, then click Calculate." + sizes + LastResult();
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
    private string LastResult() => Saved is null || string.IsNullOrEmpty(Saved.Result) || Saved.Result == PartsMissing || !SavedConnection.From(Saved.Node, Found!, Parts, _members, Edited, 0, DateTime.Now, "", "").SameSizes(Saved) ? ""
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
