using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotOM;
using SteelConnections.Core.Loads;

namespace SteelConnections.RobotAddIn;

/// <summary>Reads the bars meeting at a node and their end forces for every ULS combination.</summary>
public sealed class RobotModelReader
{
    private readonly RobotApplication _robot;
    public RobotModelReader(RobotApplication robot) => _robot = robot;

    private IRobotStructure Structure => _robot.Project.Structure;

    public sealed record ConnectedBar(int BarNumber, string Section, string Material, bool NodeIsStart);

    public int? SelectedNode()
    {
        var sel = Structure.Selections.Get(IRobotObjectType.I_OT_NODE);
        return sel.Count > 0 ? sel.Get(1) : (int?)null;
    }

    public IReadOnlyList<ConnectedBar> BarsAtNode(int node)
    {
        var list = new List<ConnectedBar>();
        var bars = Structure.Bars.GetAll();
        for (int i = 1; i <= bars.Count; i++)
        {
            var bar = (IRobotBar)bars.Get(i);
            if (bar.StartNode != node && bar.EndNode != node) continue;
            // HasLabel is a COM VARIANT_BOOL passed as int: any non-zero value (normally -1) means true.
            string section = bar.HasLabel(IRobotLabelType.I_LT_BAR_SECTION) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_BAR_SECTION) : "";
            string material = bar.HasLabel(IRobotLabelType.I_LT_MATERIAL) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_MATERIAL) : "";
            list.Add(new ConnectedBar(bar.Number, section, material, bar.StartNode == node));
        }
        return list;
    }

    /// <summary>
    /// Combinations to check. Manual combinations (I_CT_COMBINATION) for now.
    /// TODO: code combinations (I_CT_CODE_COMBINATION) are read per component; add in step 1b.
    /// </summary>
    public IReadOnlyList<(int Number, string Name)> UlsCombinations()
    {
        var result = new List<(int, string)>();
        var cases = Structure.Cases.GetAll();
        for (int i = 1; i <= cases.Count; i++)
        {
            var c = (IRobotCase)cases.Get(i);
            if (c.Type == IRobotCaseType.I_CT_COMBINATION)
            {
                var combo = (IRobotCaseCombination)c;
                if (combo.CombinationType == IRobotCombinationType.I_CBT_ULS)
                    result.Add((c.Number, c.Name));
            }
        }
        return result;
    }

    /// <summary>End forces of a bar at the connected end. Robot API returns N and N·m.</summary>
    public IEnumerable<ForceSet> EndForces(ConnectedBar bar)
    {
        double pos = bar.NodeIsStart ? 0.0 : 1.0;
        var forces = Structure.Results.Bars.Forces;
        foreach (var (num, name) in UlsCombinations())
        {
            var d = forces.Value(bar.BarNumber, num, pos);
            // Robot reports FX positive in compression; ForceSet.N is positive in tension.
            yield return new ForceSet($"{num}: {name}", -d.FX, d.FY, d.FZ, d.MX * 1e3, d.MY * 1e3, d.MZ * 1e3);
        }
    }

    public string DescribeSelectedNode()
    {
        var node = SelectedNode();
        if (node is null) return "Select one node in Robot first.";
        var sb = new StringBuilder($"Node {node}\n\n");
        foreach (var b in BarsAtNode(node.Value))
        {
            sb.AppendLine($"Bar {b.BarNumber}: {b.Section} {b.Material} ({(b.NodeIsStart ? "start" : "end")})");
            foreach (var f in EndForces(b).Take(5))
                sb.AppendLine($"   {f.CaseName}: N={f.N / 1e3:0.0} kN  Vz={f.Vz / 1e3:0.0} kN  My={f.My / 1e6:0.0} kNm");
        }
        if (UlsCombinations().Count == 0)
            sb.AppendLine("\nNo ULS combinations found. Create EN 1990 combinations first.");
        return sb.ToString();
    }
}
