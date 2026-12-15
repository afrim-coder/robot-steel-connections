using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Reporting;
using SteelConnections.Fem;
using SteelConnections.Reporting;

namespace SteelConnections.RobotApp;

/// <summary>What the reader found at one node, or the reason there is nothing to show.</summary>
public sealed class NodeReport
{
    public sealed record Row(int Bar, string End, string Section, string Material, ForceSet Forces);

    public int? Node { get; }
    public IReadOnlyList<Row> Rows { get; }
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The recognised connection, or null.</summary>
    public BeamOverColumn? Joint { get; }
    /// <summary>Design shown: the proposal, or the user's own version of it.</summary>
    public CapPlateDesign? Design { get; private set; }
    /// <summary>What the program proposed, and the forces it used.</summary>
    public CapPlateDesign? Proposed { get; }
    private readonly CapPlateInput? _input;

    /// <summary>Checks the user's geometry against the same forces.</summary>
    public void Check(CapPlateGeometry geometry)
    {
        Fem = null;
        if (_input != null) Design = CapPlateDesigner.Verify(_input.Members, geometry, _input.Forces, NationalAnnex.Netherlands);
    }
    public void ResetDesign() { Design = Proposed; Fem = null; }

    /// <summary>FEM result of the design on screen, or null.</summary>
    public CapPlateFemResult? Fem { get; set; }
    /// <summary>Reads the bar forces at the FEM model's cuts: combination, beam half length and column length in mm.</summary>
    public Func<string, double, double, CapPlateFemLoads>? ReadCuts { get; set; }
    /// <summary>Lengths of the shorter beam part and the column, mm.</summary>
    public (double Beam, double Column) BarLengths { get; set; }
    public IEnumerable<string> CaseNames => _input?.Forces.Select(f => f.CaseName) ?? new string[0];
    public string GoverningCase => Design?.CriticalConnectionCheck?.GoverningCombination ?? CaseNames.FirstOrDefault() ?? "";

    /// <summary>Reads the loads from Robot and returns the calculation, which can run on another thread.</summary>
    public Func<Action<double>, CancellationToken, CapPlateFemResult> PrepareFem(string caseName)
    {
        if (Design is null || ReadCuts is null) throw new InvalidOperationException("There is no connection to calculate.");
        string ccx = CalculixRunner.DefaultPath;
        if (!System.IO.File.Exists(ccx)) throw new InvalidOperationException("CalculiX is not installed. It must be here: " + ccx);
        var (members, geometry, annex) = (Design.Members, Design.Geometry, Design.Annex);
        var size = CapPlateFem.Size(members, geometry, BarLengths.Beam, BarLengths.Column);
        var loads = ReadCuts(caseName, size.BeamHalfLength!.Value, CapPlateFem.ColumnCut(members, geometry, size));
        return (progress, cancel) =>
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SteelConnections", "fem-" + Guid.NewGuid().ToString("N"));
            try { return CapPlateFem.Run(members, geometry, size, loads, annex, ccx, dir, progress, cancel); }
            finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { } }
        };
    }

    public string FemText() => Fem is null
        ? Design is null ? "" : "Not calculated yet. Click Run FEM in the ribbon. It takes a few minutes."
        : (Fem.Passes ? "FEM: the full load is carried within 5 % plastic strain." : $"FEM: the full load is NOT carried. {Fem.StopReason}.")
          + Environment.NewLine + $"{Fem.CaseName}. Results and colours are at {Fem.LoadFactor:P0} of the load. Calculated in {Fem.Seconds / 60:0.0} min.";

    public IEnumerable<(string[] Cells, bool Passes)> FemRows() => Fem is null ? Enumerable.Empty<(string[], bool)>() : CapPlateReport.FemRows(Fem);
    private bool Edited => Design?.Geometry != Proposed?.Geometry;

    /// <summary>Project data for the PDF, read together with the forces.</summary>
    public string ProjectName { get; set; } = "";
    public string ModelFile { get; set; } = "";
    public string RobotVersion { get; set; } = "";

    /// <summary>Writes the PDF report of the design on screen.</summary>
    public void ExportPdf(string path)
    {
        if (Design is null || _input is null || Joint is null || Node is null) throw new InvalidOperationException("There is no connection design to export.");
        var version = typeof(NodeReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        int plus = version.IndexOf('+');   // version+git commit
        if (plus >= 0) version = version.Substring(0, plus) + ", commit " + version.Substring(plus + 1, Math.Min(7, version.Length - plus - 1));
        CapPlateReport.Save(path, Design, _input.Forces, new ReportInfo(ProjectName, ModelFile, Node.Value,
            $"{Joint.BeamA.Bar}, {Joint.BeamB.Bar}", Joint.Column.Bar, DateTime.Now, RobotVersion, version, Environment.UserName, Edited, Warnings), Fem);
    }

    public string PdfFileName()
    {
        string name = $"{ProjectName} - node {Node} - cap plate.pdf";
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }
    private readonly string _noJointReason;

    /// <summary>Shown with every design, so nobody takes it for a complete one.</summary>
    public const string NotIncluded =
        "Preliminary: have an engineer check it. Not checked: lateral buckling of the beam and buckling of the column.";

    public NodeReport(int? node, IReadOnlyList<Row> rows, IReadOnlyList<string> warnings, BeamOverColumn? joint = null,
        string noJointReason = "", CapPlateInput? input = null)
    { Node = node; Rows = rows; Warnings = warnings; Joint = joint; _noJointReason = noJointReason; _input = input;
        if (input != null) Design = Proposed = CapPlateDesigner.Design(input.Members, input.Forces, NationalAnnex.Netherlands);
    }

    /// <summary>One or two lines saying what connection this is.</summary>
    public string JointText()
    {
        if (Joint is null)
            return _noJointReason == "" ? "" : "Connection type not supported yet: " + _noJointReason + ".";
        if (Design is null) return $"Beam over column found, but it can't be designed yet: {_noJointReason}.";
        var worst = Joint.Forces.OrderByDescending(f => f.ColumnCompression).FirstOrDefault();
        string text = $"Connection: {Size(Joint.BeamA.Section)} running over column {Joint.Column.Bar}, {Size(Joint.Column.Section)}. Type: cap plate.";
        return worst is null ? text : text + System.Environment.NewLine +
            $"Largest column force: {worst.ColumnCompression / 1e3:0.0} kN compression ({worst.CaseName}).";
    }

    /// <summary>Proposed connection and overall result.</summary>
    public string DesignText()
    {
        if (Design is null) return "";
        var c = Design.CriticalConnectionCheck;
        return (Design.ConnectionPasses ? "CONNECTION PASSES" : !Edited ? "CONNECTION FAILS: no passing design found, closest one shown" : "CONNECTION FAILS")
            + (c is null ? "" : $". Most used: {c.Name}, {c.Utilization:P0}.")
            + System.Environment.NewLine + (!Edited ? "Proposed: " : "Your version: ") + Design.Geometry.Describe()
            + (Design.Geometry.Stiffeners is null ? "" : $", stiffener welds a = {Design.Geometry.StiffenerWeldThroat:0}") + "."
            + System.Environment.NewLine + Design.Annex.Name + " annex. " + NotIncluded;
    }

    /// <summary>The beam itself is overloaded: separate from the connection result.</summary>
    public string BeamWarning()
    {
        if (Design is null || Design.BeamMemberPasses) return "";
        var c = Design.Outcome.Governing.First(CapPlateDesign.IsMemberCheck);
        return $"THE BEAM ITSELF IS TOO SMALL at this column: {c.Ed / 1e6:0.0} kNm against {c.Rd / 1e6:0.0} kNm ({c.Utilization:P0}). " +
               "No connection can fix this. Change the beam or the loads first.";
    }

    /// <summary>All checks as text cells: name, Ed, Rd, unit, utilization, result, combination, clause, calculation.</summary>
    public IEnumerable<(string[] Cells, bool Passes)> CheckRows()
    {
        if (Design is null) yield break;
        foreach (var c in Design.Outcome.Governing.OrderByDescending(c => c.Utilization).Concat(Design.Detailing).OrderBy(c => c.Passes))
        {
            var (ed, rd, unit) = CheckFormat.Values(c);
            yield return (new[] { c.Name, c.Utilization.ToString("0.00"), c.Passes ? "OK" : "FAILS", ed, rd, unit,
                c.GoverningCombination ?? "", c.Clause, c.Formula + "  |  " + c.Substitution }, c.Passes);
        }
    }

    public static readonly string[] CheckColumns = { "Check", "Utilization", "Result", "Design value", "Resistance", "Unit", "Combination", "Clause", "Calculation" };

    private static string Size(SectionSize s) => $"{s.Name} (h {s.H:0.#}, b {s.B:0.#}, tw {s.Tw:0.#}, tf {s.Tf:0.#}, r {s.R:0.#} mm)";

    public static NodeReport Problem(string message) => new(null, new Row[0], new[] { message });

    public string ToText()
    {
        var sb = new StringBuilder();
        if (Node != null) sb.AppendLine($"Node {Node}. N tension positive. Forces in kN, moments in kNm.");
        foreach (string w in Warnings) sb.AppendLine("! " + w);
        if (JointText() != "") sb.AppendLine(JointText());
        if (Design != null)
        {
            if (BeamWarning() != "") sb.AppendLine("! " + BeamWarning());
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
