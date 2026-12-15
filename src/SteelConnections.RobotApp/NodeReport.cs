using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;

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
    private readonly string _noJointReason;

    public NodeReport(int? node, IReadOnlyList<Row> rows, IReadOnlyList<string> warnings, BeamOverColumn? joint = null, string noJointReason = "")
    { Node = node; Rows = rows; Warnings = warnings; Joint = joint; _noJointReason = noJointReason; }

    /// <summary>One or two lines saying what connection this is.</summary>
    public string JointText()
    {
        if (Joint is null)
            return _noJointReason == "" ? "" : "Connection type not supported yet: " + _noJointReason + ".";
        var worst = Joint.Forces.OrderByDescending(f => f.ColumnCompression).FirstOrDefault();
        string text = $"Connection: {Size(Joint.BeamA.Section)} running over column {Joint.Column.Bar}, {Size(Joint.Column.Section)}. Type: cap plate.";
        return worst is null ? text : text + System.Environment.NewLine +
            $"Largest column force: {worst.ColumnCompression / 1e3:0.0} kN compression ({worst.CaseName}).";
    }

    private static string Size(SectionSize s) => $"{s.Name} (h {s.H:0.#}, b {s.B:0.#}, tw {s.Tw:0.#}, tf {s.Tf:0.#}, r {s.R:0.#} mm)";

    public static NodeReport Problem(string message) => new(null, new Row[0], new[] { message });

    public string ToText()
    {
        var sb = new StringBuilder();
        if (Node != null) sb.AppendLine($"Node {Node}. N tension positive. Forces in kN, moments in kNm.");
        foreach (string w in Warnings) sb.AppendLine("! " + w);
        if (JointText() != "") sb.AppendLine(JointText());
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
