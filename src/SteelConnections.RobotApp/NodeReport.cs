using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Reporting;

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
        if (_input != null) Design = CapPlateDesigner.Verify(_input.Members, geometry, _input.Forces, NationalAnnex.Netherlands);
    }
    public void ResetDesign() => Design = Proposed;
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
        return (Design.ConnectionPasses ? "CONNECTION PASSES" : Design == Proposed ? "CONNECTION FAILS: no passing design found, closest one shown" : "CONNECTION FAILS")
            + (c is null ? "" : $". Most used: {c.Name}, {c.Utilization:P0}.")
            + System.Environment.NewLine + (Design == Proposed ? "Proposed: " : "Your version: ") + Design.Geometry.Describe()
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
            var (k, unit, fmt) = c.Unit switch { "N" => (1e3, "kN", "0.0"), "N·mm" => (1e6, "kNm", "0.0"), "-" => (1.0, "-", "0.00"), _ => (1.0, c.Unit, "0.#") };
            yield return (new[] { c.Name, (c.Ed / k).ToString(fmt), (c.Rd / k).ToString(fmt), unit, c.Utilization.ToString("0.00"),
                c.Passes ? "OK" : "FAILS", c.GoverningCombination ?? "", c.Clause, c.Formula + "  |  " + c.Substitution }, c.Passes);
        }
    }

    public static readonly string[] CheckColumns = { "Check", "Design value", "Resistance", "Unit", "Utilization", "Result", "Combination", "Clause", "Calculation" };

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
